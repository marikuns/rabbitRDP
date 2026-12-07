/*
 * superrdp_shim - thin C wrapper around FreeRDP 3 client core.
 *
 * Provides a minimal API: start a session with a virtual monitor layout,
 * receive composited frame updates (BGRA buffer + dirty rect) and send
 * mouse/keyboard input back. The desktop framebuffer lives inside FreeRDP's
 * GDI (software rasterizer), we only expose it.
 */
#include "srdp_shim.h"
#include "srdp_platform.h"

/* order matters: winsock2.h pulls shellapi.h whose NIIF_* macros clash with
 * the rail.h enums, so include rail.h first (it includes shellapi itself at the end) */
#include <stdint.h>
#include <winpr/wtypes.h>
#include <freerdp/rail.h>

#ifdef _WIN32
#include <winsock2.h>
#include <ws2tcpip.h>
#endif

#include <freerdp/freerdp.h>
#include <freerdp/client.h>
#include <freerdp/gdi/gdi.h>
#include <freerdp/graphics.h>
#include <freerdp/pointer.h>
#include <freerdp/codec/color.h>
#include <freerdp/error.h>
#include <freerdp/constants.h>
#include <freerdp/channels/channels.h>
#include <freerdp/channels/cliprdr.h>
#include <freerdp/channels/drdynvc.h>
#include <freerdp/client/cliprdr.h>
#include <freerdp/client/disp.h>
#include <freerdp/event.h>
#include <freerdp/multitransport.h>
#include <winpr/crt.h>
#include <winpr/synch.h>
#include <winpr/thread.h>
#include <winpr/user.h>
#include <winpr/wlog.h>
#include <winpr/sysinfo.h>

#include <ctype.h>
#include <time.h>
#include <wchar.h>

#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

/* ------------------------------------------------------------------ */
/* session state                                                       */
/* ------------------------------------------------------------------ */

typedef struct
{
	rdpClientContext common; /* must be first: 3.34 client API requires it */
} srdpContext;

static HANDLE g_thread = NULL;
static CRITICAL_SECTION g_lock;
static volatile LONG g_initialized = 0;
static volatile LONG g_connected = 0; /* 1 only while a session is usable */

#ifndef _WIN32
/* Some WinPR builds expose only a subset of the Windows interlocked
 * intrinsics. GCC/Clang atomics provide the same semantics on POSIX. */
#ifdef InterlockedExchange
#undef InterlockedExchange
#endif
#ifdef InterlockedIncrement
#undef InterlockedIncrement
#endif
#ifdef InterlockedCompareExchange
#undef InterlockedCompareExchange
#endif
#define InterlockedExchange(ptr, value) \
	__atomic_exchange_n((LONG*)(ptr), (value), __ATOMIC_SEQ_CST)
#define InterlockedIncrement(ptr) \
	__atomic_add_fetch((LONG*)(ptr), 1, __ATOMIC_SEQ_CST)
#define InterlockedCompareExchange(ptr, exchange, comparand)                  \
	({                                                                     \
		LONG _srdp_expected = (comparand);                              \
		__atomic_compare_exchange_n((LONG*)(ptr), &_srdp_expected,     \
		                            (exchange), 0, __ATOMIC_SEQ_CST,   \
		                            __ATOMIC_SEQ_CST);                   \
		_srdp_expected;                                                  \
	})
#endif

/* InterlockedOr is a Windows intrinsic and is not provided by WinPR on POSIX. */
static LONG srdp_atomic_load(volatile LONG* value)
{
#ifdef _WIN32
	return InterlockedOr(value, 0);
#else
	return __atomic_load_n(value, __ATOMIC_SEQ_CST);
#endif
}

/* config copy (owned) */
static char* g_host = NULL;
static char* g_username = NULL;
static char* g_password = NULL;
static char* g_domain = NULL;
static rdpMonitor* g_monitors = NULL;
static UINT32 g_monitor_count = 0;
static UINT16 g_port = 3389;
static int32_t g_enable_audio = 0;
static int32_t g_enable_microphone = 0;
static int32_t g_enable_clipboard = 1;
static int32_t g_enable_udp = 0;
static int32_t g_frame_ack = 2;
static int32_t g_enable_gfx = 1;
static int32_t g_color_depth = 32;
static int32_t g_gfx_mode = 3;
static int32_t g_disable_wallpaper = 0;
static int32_t g_disable_full_window_drag = 0;
static int32_t g_disable_menu_anims = 0;
static int32_t g_disable_themes = 0;
static int32_t g_allow_font_smoothing = 1;
static int32_t g_allow_desktop_composition = 1;
static int32_t g_connection_type = 0;
static int32_t g_network_auto_detect = 0;
static int32_t g_enable_live_layout = 1;
/* server Error Info code captured before freerdp_disconnect() resets rdp->errorInfo */
static UINT32 g_last_error_info = 0;

/* callbacks */
static void* g_user = NULL;
static srdp_frame_cb g_frame_cb = NULL;
static srdp_size_cb g_size_cb = NULL;
static srdp_state_cb g_state_cb = NULL;
static srdp_log_cb g_log_cb = NULL;
static srdp_cursor_cb g_cursor_cb = NULL;
static srdp_cert_cb g_cert_cb = NULL;
static srdp_capabilities_cb g_cap_cb = NULL;
static volatile LONG g_capabilities = 0;

/* Text clipboard bridge (rdpdr-style local OS integration lives on the managed
 * side; the shim only speaks the cliprdr protocol). */
static CRITICAL_SECTION g_clipboard_lock;
static CliprdrClientContext* g_cliprdr = NULL;
static BOOL g_cliprdr_ready = FALSE;
static BOOL g_clipboard_dirty = FALSE;
static uint8_t* g_clipboard_local = NULL;
static int32_t g_clipboard_local_size = 0;
static srdp_clipboard_text_cb g_clipboard_text_cb = NULL;

/* Display control ([MS-RDPEDISP]): the managed side queues a layout, the RDP
 * thread sends it after the server caps arrive. */
static CRITICAL_SECTION g_display_lock;
static DispClientContext* g_disp = NULL;
static BOOL g_disp_caps_ready = FALSE;
static UINT32 g_disp_max_monitors = 16;
static ULONGLONG g_disp_caps_tick = 0;
static BOOL g_display_pending = FALSE;
static rdpMonitor* g_display_pending_monitors = NULL;
static UINT32 g_display_pending_count = 0;
static srdp_display_result_cb g_display_result_cb = NULL;

/* Connection metrics: FreeRDP stats are sampled on the RDP thread; the UI
 * reads only the protected snapshot. */
static CRITICAL_SECTION g_metrics_lock;
static srdp_metrics g_metrics;
static volatile LONG g_frame_total = 0;
static int g_metrics_indexes_ready = 0;
static size_t g_stat_bytes_received = (size_t)-1;
static size_t g_stat_bytes_sent = (size_t)-1;
static size_t g_stat_bandwidth_kbps = (size_t)-1;
static size_t g_stat_rtt_base = (size_t)-1;
static size_t g_stat_rtt_average = (size_t)-1;

static void srdp_log(int32_t level, const char* fmt, ...);
static void srdp_display_attach(DispClientContext* disp);
static void srdp_display_detach(void);
static void srdp_display_pump(freerdp* instance);
static void srdp_display_reset(void);

static void srdp_publish_capabilities(void)
{
	srdp_capabilities_cb cb = g_cap_cb;
	void* user = g_user;
	if (cb)
		cb(user, (int32_t)srdp_atomic_load(&g_capabilities));
}

static void srdp_update_capability(int32_t mask, int enabled)
{
	const LONG before = srdp_atomic_load(&g_capabilities);
	const LONG after = enabled ? (before | mask) : (before & ~mask);
	if (after == before)
		return;

	InterlockedExchange(&g_capabilities, after);
	srdp_publish_capabilities();
}

static void srdp_reset_capabilities(void)
{
	if (srdp_atomic_load(&g_capabilities) == 0)
		return;

	InterlockedExchange(&g_capabilities, 0);
	srdp_publish_capabilities();
}

static int32_t srdp_channel_capability(const char* name)
{
	if (!name)
		return 0;
	if (strcmp(name, "rdpsnd") == 0 || strcmp(name, "AUDIO_PLAYBACK_DVC") == 0)
		return SRDP_CAP_AUDIO_PLAYBACK;
	if (strcmp(name, "audin") == 0 || strcmp(name, "ainput") == 0 ||
	    strcmp(name, "AUDIO_INPUT_DVC") == 0)
		return SRDP_CAP_AUDIO_CAPTURE;
	if (strcmp(name, "cliprdr") == 0)
		return SRDP_CAP_CLIPBOARD;
	return 0;
}

/* ------------------------------------------------------------------ */
/* text clipboard bridge (cliprdr <-> managed local clipboard)         */
/* ------------------------------------------------------------------ */

static void srdp_clipboard_send_capabilities(CliprdrClientContext* cliprdr)
{
	CLIPRDR_CAPABILITIES capabilities = { 0 };
	CLIPRDR_GENERAL_CAPABILITY_SET general = { 0 };

	if (!cliprdr || !cliprdr->ClientCapabilities)
		return;

	general.capabilitySetType = CB_CAPSTYPE_GENERAL;
	general.capabilitySetLength = CB_CAPSTYPE_GENERAL_LEN;
	general.version = CB_CAPS_VERSION_2;
	general.generalFlags = CB_USE_LONG_FORMAT_NAMES;

	capabilities.cCapabilitiesSets = 1;
	capabilities.capabilitySets = (CLIPRDR_CAPABILITY_SET*)&general;
	cliprdr->ClientCapabilities(cliprdr, &capabilities);
}

/* Advertises the current local text (or an empty format list). Must be called
 * on the RDP thread. */
static void srdp_clipboard_send_format_list(CliprdrClientContext* cliprdr)
{
	CLIPRDR_FORMAT_LIST formatList = { 0 };
	CLIPRDR_FORMAT format = { 0 };

	if (!cliprdr || !cliprdr->ClientFormatList)
		return;

	EnterCriticalSection(&g_clipboard_lock);
	formatList.common.msgType = CB_FORMAT_LIST;
	formatList.common.msgFlags = 0;

	if (g_clipboard_local && g_clipboard_local_size > 0)
	{
		format.formatId = CF_UNICODETEXT;
		format.formatName = NULL;
		formatList.numFormats = 1;
		formatList.formats = &format;
	}

	cliprdr->ClientFormatList(cliprdr, &formatList);
	g_clipboard_dirty = FALSE;
	LeaveCriticalSection(&g_clipboard_lock);
}

static void srdp_clipboard_send_format_list_response(CliprdrClientContext* cliprdr, BOOL ok)
{
	CLIPRDR_FORMAT_LIST_RESPONSE response = { 0 };

	if (!cliprdr || !cliprdr->ClientFormatListResponse)
		return;

	response.common.msgType = CB_FORMAT_LIST_RESPONSE;
	response.common.msgFlags = ok ? CB_RESPONSE_OK : CB_RESPONSE_FAIL;
	cliprdr->ClientFormatListResponse(cliprdr, &response);
}

static UINT srdp_clipboard_on_server_capabilities(
    CliprdrClientContext* cliprdr, const CLIPRDR_CAPABILITIES* capabilities)
{
	(void)cliprdr;
	(void)capabilities;
	return CHANNEL_RC_OK;
}

static UINT srdp_clipboard_on_monitor_ready(CliprdrClientContext* cliprdr,
                                            const CLIPRDR_MONITOR_READY* monitorReady)
{
	(void)monitorReady;
	if (!cliprdr)
		return ERROR_INVALID_PARAMETER;

	g_cliprdr = cliprdr;
	g_cliprdr_ready = TRUE;
	g_clipboard_dirty = TRUE;

	srdp_clipboard_send_capabilities(cliprdr);
	srdp_clipboard_send_format_list(cliprdr);
	srdp_log(2, "clipboard: monitor ready, text bridge active");
	return CHANNEL_RC_OK;
}

static UINT srdp_clipboard_on_server_format_list(
    CliprdrClientContext* cliprdr, const CLIPRDR_FORMAT_LIST* formatList)
{
	BOOL hasText = FALSE;
	UINT32 index;

	if (!cliprdr || !formatList)
		return ERROR_INVALID_PARAMETER;

	for (index = 0; index < formatList->numFormats; index++)
	{
		if (formatList->formats[index].formatId == CF_UNICODETEXT)
		{
			hasText = TRUE;
			break;
		}
	}

	srdp_log(1, "clipboard: server formats=%u text=%d", formatList->numFormats,
	         hasText ? 1 : 0);
	srdp_clipboard_send_format_list_response(cliprdr, TRUE);

	/* Fetch text only; other formats are intentionally ignored. */
	if (hasText && cliprdr->ClientFormatDataRequest)
	{
		CLIPRDR_FORMAT_DATA_REQUEST request = { 0 };
		request.common.msgType = CB_FORMAT_DATA_REQUEST;
		request.requestedFormatId = CF_UNICODETEXT;
		cliprdr->ClientFormatDataRequest(cliprdr, &request);
	}

	return CHANNEL_RC_OK;
}

static UINT srdp_clipboard_on_server_format_list_response(
    CliprdrClientContext* cliprdr, const CLIPRDR_FORMAT_LIST_RESPONSE* response)
{
	(void)cliprdr;
	(void)response;
	return CHANNEL_RC_OK;
}

static UINT srdp_clipboard_on_server_format_data_request(
    CliprdrClientContext* cliprdr, const CLIPRDR_FORMAT_DATA_REQUEST* request)
{
	CLIPRDR_FORMAT_DATA_RESPONSE response = { 0 };
	BOOL verified = FALSE;

	if (!cliprdr || !request || !cliprdr->ClientFormatDataResponse)
		return ERROR_INVALID_PARAMETER;

	response.common.msgType = CB_FORMAT_DATA_RESPONSE;

	EnterCriticalSection(&g_clipboard_lock);
	if (request->requestedFormatId == CF_UNICODETEXT && g_clipboard_local &&
	    g_clipboard_local_size > 0)
	{
		response.common.msgFlags = CB_RESPONSE_OK;
		response.common.dataLen = (UINT32)g_clipboard_local_size;
		response.requestedFormatData = g_clipboard_local;
		verified = TRUE;
	}
	else
	{
		response.common.msgFlags = CB_RESPONSE_FAIL;
		response.common.dataLen = 0;
		response.requestedFormatData = NULL;
	}

	cliprdr->ClientFormatDataResponse(cliprdr, &response);
	LeaveCriticalSection(&g_clipboard_lock);

	srdp_log(1, "clipboard: server requested local text (format=%u, ok=%d)",
	         request->requestedFormatId, verified ? 1 : 0);

	if (verified)
		srdp_update_capability(SRDP_CAP_CLIPBOARD_VERIFIED, 1);

	return CHANNEL_RC_OK;
}

static UINT srdp_clipboard_on_server_format_data_response(
    CliprdrClientContext* cliprdr, const CLIPRDR_FORMAT_DATA_RESPONSE* response)
{
	(void)cliprdr;

	if (!response || (response->common.msgFlags & CB_RESPONSE_FAIL) ||
	    !response->requestedFormatData || response->common.dataLen < 2)
		return CHANNEL_RC_OK;

	srdp_log(1, "clipboard: remote text %u bytes", response->common.dataLen);
	srdp_update_capability(SRDP_CAP_CLIPBOARD_VERIFIED, 1);

	if (g_clipboard_text_cb)
		g_clipboard_text_cb(g_user, response->requestedFormatData,
		                    (int32_t)response->common.dataLen);

	return CHANNEL_RC_OK;
}

static void srdp_clipboard_attach(CliprdrClientContext* cliprdr)
{
	if (!cliprdr)
		return;

	g_cliprdr = cliprdr;
	g_cliprdr_ready = FALSE;
	g_clipboard_dirty = TRUE;

	cliprdr->ServerCapabilities = srdp_clipboard_on_server_capabilities;
	cliprdr->MonitorReady = srdp_clipboard_on_monitor_ready;
	cliprdr->ServerFormatList = srdp_clipboard_on_server_format_list;
	cliprdr->ServerFormatListResponse = srdp_clipboard_on_server_format_list_response;
	cliprdr->ServerFormatDataRequest = srdp_clipboard_on_server_format_data_request;
	cliprdr->ServerFormatDataResponse = srdp_clipboard_on_server_format_data_response;
}

static void srdp_clipboard_detach(void)
{
	g_cliprdr = NULL;
	g_cliprdr_ready = FALSE;
	g_clipboard_dirty = TRUE;
}

static void srdp_clipboard_pump(void)
{
	CliprdrClientContext* cliprdr = g_cliprdr;

	if (!cliprdr || !g_cliprdr_ready || !g_clipboard_dirty)
		return;

	srdp_clipboard_send_format_list(cliprdr);
}

static void srdp_clipboard_reset(void)
{
	EnterCriticalSection(&g_clipboard_lock);
	free(g_clipboard_local);
	g_clipboard_local = NULL;
	g_clipboard_local_size = 0;
	g_clipboard_dirty = FALSE;
	g_cliprdr = NULL;
	g_cliprdr_ready = FALSE;
	LeaveCriticalSection(&g_clipboard_lock);
}

/* ------------------------------------------------------------------ */
/* connection metrics                                                  */
/* ------------------------------------------------------------------ */

static void srdp_metrics_init_indexes(void)
{
	size_t index;

	if (g_metrics_indexes_ready)
		return;

	const size_t count = freerdp_client_stats_max_index();
	for (index = 0; index < count; index++)
	{
		const char* name = freerdp_client_stats_name_for_index(index);
		if (!name)
			continue;
		if (strcmp(name, "NETWORK_BYTES_RECEIVED") == 0)
			g_stat_bytes_received = index;
		else if (strcmp(name, "NETWORK_BYTES_SENT") == 0)
			g_stat_bytes_sent = index;
		else if (strcmp(name, "NETWORK_BANDWIDTH_KBPS") == 0)
			g_stat_bandwidth_kbps = index;
		else if (strcmp(name, "NETWORK_RTT_BASE_MS") == 0)
			g_stat_rtt_base = index;
		else if (strcmp(name, "NETWORK_RTT_AVERAGE_MS") == 0)
			g_stat_rtt_average = index;
	}

	g_metrics_indexes_ready = 1;
}

static uint64_t srdp_metrics_stat(const rdpContext* context, size_t index)
{
	if (!context || index == (size_t)-1)
		return 0;
	return freerdp_client_stats_value_for_index(context, index);
}

/* Sum every RDPGFX codec payload counter (`*_BYTES`). Unlike the transport
 * counters these also grow when graphics arrive over the UDP tunnel. */
static uint64_t srdp_metrics_graphics_bytes(const rdpContext* context)
{
	uint64_t total = 0;
	const size_t count = freerdp_client_stats_max_index();

	for (size_t index = 0; index < count; index++)
	{
		const char* name = freerdp_client_stats_name_for_index(index);
		if (!name)
			continue;
		const size_t length = strlen(name);
		if (length < 6 || strcmp(name + length - 6, "_BYTES") != 0)
			continue;
		total += freerdp_client_stats_value_for_index(context, index);
	}

	return total;
}

static void srdp_metrics_sample(rdpContext* context)
{
	srdp_metrics metrics;

	if (!context)
		return;

	memset(&metrics, 0, sizeof(metrics));

	metrics.bytes_received = srdp_metrics_stat(context, g_stat_bytes_received);
	metrics.bytes_sent = srdp_metrics_stat(context, g_stat_bytes_sent);
	metrics.bandwidth_kbps = (int32_t)srdp_metrics_stat(context, g_stat_bandwidth_kbps);
	metrics.rtt_base_ms = (int32_t)srdp_metrics_stat(context, g_stat_rtt_base);
	metrics.rtt_ms = (int32_t)srdp_metrics_stat(context, g_stat_rtt_average);
	if (metrics.rtt_ms <= 0)
		metrics.rtt_ms = metrics.rtt_base_ms;
	metrics.frames_total = (uint64_t)srdp_atomic_load(&g_frame_total);
	metrics.bytes_graphics = srdp_metrics_graphics_bytes(context);
	metrics.udp_active =
	    (freerdp_multitransport_get_tunnel_state(context, TUNNELTYPE_UDPFECR) ==
	         FREERDP_MULTITRANSPORT_TUNNEL_READY ||
	     freerdp_multitransport_get_tunnel_state(context, TUNNELTYPE_UDPFECL) ==
	         FREERDP_MULTITRANSPORT_TUNNEL_READY)
	        ? 1
	        : 0;

	srdp_log(1, "metrics: rx=%llu gfx=%llu frames=%llu udp=%d",
	         (unsigned long long)metrics.bytes_received,
	         (unsigned long long)metrics.bytes_graphics,
	         (unsigned long long)metrics.frames_total, (int)metrics.udp_active);

	EnterCriticalSection(&g_metrics_lock);
	g_metrics = metrics;
	LeaveCriticalSection(&g_metrics_lock);
}

static void srdp_metrics_reset(void)
{
	InterlockedExchange(&g_frame_total, 0);

	if (!g_initialized)
		return;

	EnterCriticalSection(&g_metrics_lock);
	memset(&g_metrics, 0, sizeof(g_metrics));
	LeaveCriticalSection(&g_metrics_lock);
}

/* logging */
static int32_t g_log_level = 2; /* info */
static LONG g_logger_installed = 0;

static void srdp_log(int32_t level, const char* fmt, ...)
{
	if (!g_log_cb || level < g_log_level || level > 5)
		return;

	char msg[1024];
	va_list args;
	va_start(args, fmt);
	vsnprintf(msg, sizeof(msg), fmt, args);
	va_end(args);
	g_log_cb(g_user, level, msg);
}

/* ------------------------------------------------------------------ */
/* trusted certificate store                                           */
/* ------------------------------------------------------------------ */

/* FreeRDP has no setting for the certificate directory: it stores
 * <ConfigPath>\certs\server\<host>_<port>.pem. We pick the root here:
 *  - next to the exe when a "portable.flag" marker is present,
 *  - otherwise in the per-user profile (%APPDATA%\RabbitRDP\server_certs),
 *  - falling back to the profile when the chosen folder is not writable,
 *  - leaving FreeRDP's own default when even that fails. */
static char g_cert_store_root[SRDP_PATH_MAX] = { 0 };
static BOOL g_cert_store_ready = FALSE;

/* One-time move of certificates trusted by earlier versions, which kept them in
 * FreeRDP's own store. Without it every known server would look "changed". */
static void srdp_migrate_legacy_certs(const char* root)
{
	char dest[SRDP_PATH_MAX];
	snprintf(dest, sizeof(dest), "%s%ccerts%cserver", root, SRDP_PATH_SEP, SRDP_PATH_SEP);
	if (srdp_has_pem(dest))
		return;

	char base[SRDP_PATH_MAX];
	if (!srdp_app_data_dir(base, sizeof(base)))
		return;

	const char* legacy[] = { "freerdp", "FreeRDP" };
	for (size_t i = 0; i < sizeof(legacy) / sizeof(legacy[0]); i++)
	{
		char src[SRDP_PATH_MAX];
		snprintf(src, sizeof(src), "%s%c%s%cserver", base, SRDP_PATH_SEP, legacy[i],
		         SRDP_PATH_SEP);
		if (!srdp_has_pem(src))
			continue;
		if (!srdp_ensure_dir(dest))
			return;
		if (srdp_copy_pems(src, dest) > 0)
			srdp_log(2, "certificate store: copied trusted certificates from %s", src);
	}
}

static void srdp_resolve_cert_store(void)
{
	char exe[SRDP_PATH_MAX];
	char portable[SRDP_PATH_MAX];
	char profile[SRDP_PATH_MAX];
	char data[SRDP_PATH_MAX];
	BOOL portable_ok = FALSE;
	BOOL profile_ok = FALSE;

	g_cert_store_root[0] = '\0';
	g_cert_store_ready = FALSE;

	if (srdp_exe_dir(exe, sizeof(exe)))
	{
		char marker[SRDP_PATH_MAX];
		snprintf(marker, sizeof(marker), "%s%cportable.flag", exe, SRDP_PATH_SEP);
		if (srdp_file_exists(marker))
		{
			snprintf(portable, sizeof(portable), "%s%cserver_certs", exe, SRDP_PATH_SEP);
			portable_ok = srdp_dir_writable(portable);
			if (!portable_ok)
				srdp_log(3, "portable.flag found but %s is not writable; "
				            "using the profile folder",
				         portable);
		}
	}

	if (!portable_ok && srdp_user_data_dir(data, sizeof(data)))
	{
		snprintf(profile, sizeof(profile), "%s%cserver_certs", data, SRDP_PATH_SEP);
		profile_ok = srdp_dir_writable(profile);
	}

	if (portable_ok)
	{
		strncpy(g_cert_store_root, portable, sizeof(g_cert_store_root) - 1);
		g_cert_store_ready = TRUE;
	}
	else if (profile_ok)
	{
		strncpy(g_cert_store_root, profile, sizeof(g_cert_store_root) - 1);
		g_cert_store_ready = TRUE;
	}

	if (!g_cert_store_ready)
	{
		srdp_log(3, "no writable certificate store; using the FreeRDP default");
		return;
	}

	srdp_migrate_legacy_certs(g_cert_store_root);
	srdp_log(2, "certificate store: %s", g_cert_store_root);
}

/* WinPR log appender: forwards every FreeRDP log line to the managed side */
static BOOL srdp_log_message(const wLogMessage* msg)
{
	if (!msg || !g_log_cb)
		return TRUE;

	char line[2048];
	const char* prefix = msg->PrefixString ? msg->PrefixString : "";
	const char* text = msg->TextString ? msg->TextString : "";
	snprintf(line, sizeof(line), "%s%s", prefix, text);

	size_t len = strlen(line);
	while (len > 0 && (line[len - 1] == '\n' || line[len - 1] == '\r'))
		line[--len] = '\0';

	g_log_cb(g_user, (int32_t)msg->Level, line);
	return TRUE;
}

static void srdp_logger_init(void)
{
	if (InterlockedCompareExchange(&g_logger_installed, 0, 0) == 1)
		return;

	wLog* root = WLog_GetRoot();
	if (!root)
		return;

	WLog_SetLogLevel(root, (DWORD)g_log_level);

	wLogCallbacks callbacks = { 0 };
	callbacks.message = srdp_log_message;

	WLog_SetLogAppenderType(root, WLOG_APPENDER_CALLBACK);
	wLogAppender* appender = WLog_GetLogAppender(root);
	if (appender)
	{
		WLog_ConfigureAppender(appender, "callbacks", &callbacks);
		WLog_OpenAppender(root);
	}
	InterlockedExchange(&g_logger_installed, 1);
}

static freerdp* g_instance = NULL;
static volatile LONG g_run = 0;
static volatile LONG g_reconnect_requested = 0;

/* original gdi hook saved so we can restore / chain if needed */
static pEndPaint g_orig_end_paint = NULL;
static pBeginPaint g_orig_begin_paint = NULL;

/* raw framebuffer dump request (used for debugging) */
static char g_dump_req_path[1024] = { 0 };
static volatile LONG g_dump_req = 0;

/* ------------------------------------------------------------------ */
/* display control ([MS-RDPEDISP])                                     */
/* ------------------------------------------------------------------ */

static void srdp_display_report(int32_t result)
{
	int32_t width = 0;
	int32_t height = 0;

	if (g_instance && g_instance->context && g_instance->context->settings)
	{
		width = (int32_t)freerdp_settings_get_uint32(g_instance->context->settings,
		                                            FreeRDP_DesktopWidth);
		height = (int32_t)freerdp_settings_get_uint32(g_instance->context->settings,
		                                             FreeRDP_DesktopHeight);
	}

	if (result == SRDP_OK)
		srdp_log(2, "display control: layout sent, desktop %dx%d", (int)width, (int)height);
	else
		srdp_log(3, "display control: layout failed, rc=%d, desktop %dx%d", (int)result,
		         (int)width, (int)height);

	srdp_display_result_cb cb = g_display_result_cb;
	if (cb)
		cb(g_user, result, width, height);
}

static UINT srdp_display_on_caps(DispClientContext* disp, UINT32 maxMonitors,
                                 UINT32 maxMonitorAreaFactorA, UINT32 maxMonitorAreaFactorB)
{
	WINPR_UNUSED(disp);

	EnterCriticalSection(&g_display_lock);
	g_disp_caps_ready = TRUE;
	g_disp_max_monitors = (maxMonitors > 0 && maxMonitors <= 16) ? maxMonitors : 16;
	g_disp_caps_tick = GetTickCount64();
	LeaveCriticalSection(&g_display_lock);

	srdp_log(2, "display control: caps maxMonitors=%u area=%u/%u", (unsigned)maxMonitors,
	         (unsigned)maxMonitorAreaFactorA, (unsigned)maxMonitorAreaFactorB);
	srdp_update_capability(SRDP_CAP_DISPLAY_CONTROL, 1);
	return CHANNEL_RC_OK;
}

static void srdp_display_attach(DispClientContext* disp)
{
	if (!disp)
		return;

	EnterCriticalSection(&g_display_lock);
	g_disp = disp;
	g_disp_caps_ready = FALSE;
	g_disp_max_monitors = 16;
	LeaveCriticalSection(&g_display_lock);

	disp->DisplayControlCaps = srdp_display_on_caps;
	srdp_log(2, "display control: channel connected, waiting for caps");
}

static void srdp_display_detach(void)
{
	BOOL had_pending = FALSE;

	EnterCriticalSection(&g_display_lock);
	had_pending = g_display_pending;
	g_display_pending = FALSE;
	free(g_display_pending_monitors);
	g_display_pending_monitors = NULL;
	g_display_pending_count = 0;
	g_disp = NULL;
	g_disp_caps_ready = FALSE;
	g_disp_max_monitors = 16;
	LeaveCriticalSection(&g_display_lock);

	srdp_update_capability(SRDP_CAP_DISPLAY_CONTROL, 0);
	if (had_pending)
		srdp_display_report(SRDP_ERR_UNSUPPORTED);
}

static void srdp_display_reset(void)
{
	EnterCriticalSection(&g_display_lock);
	g_display_pending = FALSE;
	free(g_display_pending_monitors);
	g_display_pending_monitors = NULL;
	g_display_pending_count = 0;
	g_disp = NULL;
	g_disp_caps_ready = FALSE;
	g_disp_max_monitors = 16;
	LeaveCriticalSection(&g_display_lock);
}

/* Runs on the RDP thread after event handles have been processed. */
static void srdp_display_pump(freerdp* instance)
{
	DispClientContext* disp = NULL;
	rdpMonitor* monitors = NULL;
	UINT32 count = 0;
	UINT32 max_monitors = 16;
	BOOL unsupported = FALSE;
	BOOL busy = FALSE;

	if (!instance || !instance->context)
		return;

	EnterCriticalSection(&g_display_lock);
	if (!g_display_pending)
	{
		LeaveCriticalSection(&g_display_lock);
		return;
	}

	if (!g_disp)
	{
		unsupported = TRUE;
	}
	else if (!g_disp_caps_ready)
	{
		busy = TRUE;
	}
	else
	{
		/* Windows ignores a layout sent too soon after DisplayControlCaps.
		 * FreeRDP's own clients wait 500 ms here (RESIZE_MIN_DELAY_NS). */
		const ULONGLONG elapsed = GetTickCount64() - g_disp_caps_tick;
		if (elapsed < 500)
		{
			busy = TRUE;
		}
		else
		{
			disp = g_disp;
			max_monitors = g_disp_max_monitors;
			monitors = g_display_pending_monitors;
			count = g_display_pending_count;
			g_display_pending_monitors = NULL;
			g_display_pending_count = 0;
			g_display_pending = FALSE;
		}
	}
	LeaveCriticalSection(&g_display_lock);

	if (busy)
		return;

	if (unsupported)
	{
		EnterCriticalSection(&g_display_lock);
		g_display_pending = FALSE;
		free(g_display_pending_monitors);
		g_display_pending_monitors = NULL;
		g_display_pending_count = 0;
		LeaveCriticalSection(&g_display_lock);
		srdp_display_report(SRDP_ERR_UNSUPPORTED);
		return;
	}

	if (!disp || !disp->SendMonitorLayout || count == 0 || count > max_monitors)
	{
		free(monitors);
		srdp_display_report((count > max_monitors) ? SRDP_ERR_PARAM : SRDP_ERR_DISPLAY);
		return;
	}

	rdpSettings* settings = instance->context->settings;
	DISPLAY_CONTROL_MONITOR_LAYOUT* layouts =
	    (DISPLAY_CONTROL_MONITOR_LAYOUT*)calloc(count, sizeof(DISPLAY_CONTROL_MONITOR_LAYOUT));
	if (!layouts)
	{
		free(monitors);
		srdp_display_report(SRDP_ERR_ALLOC);
		return;
	}

	/* [MS-RDPEDISP] positions monitors relative to the primary monitor, which
	 * must sit at (0,0). The managed layout uses local screen coordinates, so
	 * shift the whole group by the primary's position. Reconnect does the same
	 * through freerdp_settings_set_monitor_def_array_sorted(); without this the
	 * server silently ignores the layout. */
	INT32 origin_x = 0;
	INT32 origin_y = 0;
	BOOL have_primary = FALSE;
	for (UINT32 i = 0; i < count; i++)
	{
		if (monitors[i].is_primary)
		{
			origin_x = monitors[i].x;
			origin_y = monitors[i].y;
			have_primary = TRUE;
			break;
		}
	}
	if (!have_primary)
	{
		origin_x = monitors[0].x;
		origin_y = monitors[0].y;
	}

	for (UINT32 i = 0; i < count; i++)
	{
		const rdpMonitor* monitor = &monitors[i];
		DISPLAY_CONTROL_MONITOR_LAYOUT* layout = &layouts[i];
		const BOOL primary = monitor->is_primary || (!have_primary && i == 0);
		layout->Flags = primary ? DISPLAY_CONTROL_MONITOR_PRIMARY : 0;
		layout->Left = monitor->x - origin_x;
		layout->Top = monitor->y - origin_y;
		layout->Width = (UINT32)monitor->width;
		layout->Height = (UINT32)monitor->height;
		layout->Orientation = ORIENTATION_LANDSCAPE;
		layout->PhysicalWidth = 0;
		layout->PhysicalHeight = 0;
		layout->DesktopScaleFactor = settings
		    ? freerdp_settings_get_uint32(settings, FreeRDP_DesktopScaleFactor)
		    : 0;
		layout->DeviceScaleFactor =
		    settings ? freerdp_settings_get_uint32(settings, FreeRDP_DeviceScaleFactor) : 0;

		srdp_log(2, "display control: layout[%u]: %ux%u at %d,%d%s", i,
		         (unsigned)layout->Width, (unsigned)layout->Height, (int)layout->Left,
		         (int)layout->Top, primary ? " (primary)" : "");
	}

	const UINT rc = disp->SendMonitorLayout(disp, count, layouts);
	free(layouts);

	if (rc != CHANNEL_RC_OK)
	{
		free(monitors);
		srdp_display_report(SRDP_ERR_DISPLAY);
		return;
	}

	/* Keep the last applied layout for diagnostics and future reconnects. */
	EnterCriticalSection(&g_lock);
	free(g_monitors);
	g_monitors = monitors;
	g_monitor_count = count;
	LeaveCriticalSection(&g_lock);

	srdp_display_report(SRDP_OK);
}

static void notify_state(int32_t state, const char* info)
{
	srdp_state_cb cb = g_state_cb;
	void* user = g_user;
	if (cb)
		cb(user, state, info);

	switch (state)
	{
		case SRDP_STATE_CONNECTING:
			srdp_log(2, "connecting...");
			break;
		case SRDP_STATE_CONNECTED:
			srdp_log(2, "connected");
			break;
		case SRDP_STATE_ERROR:
			srdp_log(4, "connection error: %s", info ? info : "unknown");
			break;
		case SRDP_STATE_DISCONNECTED:
			srdp_log(2, "disconnected");
			break;
		default:
			break;
	}
}

/* Human-readable reason for the last disconnect (server Error Info PDU). */
static const char* srdp_disconnect_reason(freerdp* instance)
{
	UINT32 code = g_last_error_info;
	if (code == 0 && instance && instance->context)
		code = freerdp_error_info(instance);

	if (code != 0)
	{
		const char* text = freerdp_get_error_info_string(code);
		if (text && text[0])
			return text;
	}
	return "connection ended";
}

/* ------------------------------------------------------------------ */
/* frame hooks                                                         */
/* ------------------------------------------------------------------ */

static BOOL srdp_begin_paint(rdpContext* context)
{
	rdpGdi* gdi = context->gdi;
	WINPR_ASSERT(gdi);
	WINPR_ASSERT(gdi->primary);
	WINPR_ASSERT(gdi->primary->hdc);
	WINPR_ASSERT(gdi->primary->hdc->hwnd);
	WINPR_ASSERT(gdi->primary->hdc->hwnd->invalid);
	gdi->primary->hdc->hwnd->invalid->null = TRUE;
	return TRUE;
}

static BOOL srdp_end_paint(rdpContext* context)
{
	rdpGdi* gdi = context->gdi;
	if (!gdi || !gdi->primary || !gdi->primary->hdc || !gdi->primary->hdc->hwnd ||
	    !gdi->primary->hdc->hwnd->invalid || !gdi->primary_buffer)
		return TRUE;

	const HGDI_RGN rgn = gdi->primary->hdc->hwnd->invalid;
	if (!rgn->null && g_frame_cb)
	{
		/* the GDI invalid region is not always in bounds (graphics resets, surface
		 * frames): clamp it to the desktop before touching the framebuffer */
		int32_t x0 = rgn->x;
		int32_t y0 = rgn->y;
		int32_t x1 = rgn->x + rgn->w;
		int32_t y1 = rgn->y + rgn->h;
		if (x0 < 0)
			x0 = 0;
		if (y0 < 0)
			y0 = 0;
		if (x1 > gdi->width)
			x1 = gdi->width;
		if (y1 > gdi->height)
			y1 = gdi->height;
		if (x1 <= x0 || y1 <= y0)
			return TRUE;

		g_frame_cb(g_user, gdi->primary_buffer, (int32_t)gdi->stride, x0, y0, x1 - x0, y1 - y0);
		InterlockedIncrement(&g_frame_total);

		static LONG frame_count = 0;
		const LONG n = InterlockedIncrement(&frame_count);

		/* immediate dump request from the frontend (same frame as a screenshot) */
		if (InterlockedExchange(&g_dump_req, 0) == 1)
		{
			FILE* f = fopen(g_dump_req_path, "wb");
			if (f)
			{
				const size_t size = (size_t)gdi->height * gdi->stride;
				fwrite(gdi->primary_buffer, 1, size, f);
				fclose(f);
				srdp_log(2, "raw framebuffer dumped (request) at frame %ld: %dx%d stride %u", n,
				         gdi->width, gdi->height, (unsigned)gdi->stride);
			}
			else
				srdp_log(4, "raw dump request failed: %s", g_dump_req_path);
		}

		/* optional raw framebuffer dump for debugging (env SRDP_DUMP_RAW=<path.raw>, SRDP_DUMP_FRAME=N) */
		{
			static LONG dump_target = -2;
			if (dump_target == -2)
			{
				const char* path = getenv("SRDP_DUMP_RAW");
				const char* tv = getenv("SRDP_DUMP_FRAME");
				dump_target = (path && path[0]) ? (tv ? (LONG)atoi(tv) : 0) : 0;
				if (dump_target <= 0)
					dump_target = (path && path[0]) ? 1 : 0;
			}
			if (dump_target > 0 && n >= dump_target)
			{
				dump_target = 0;
				const char* path = getenv("SRDP_DUMP_RAW");
				FILE* f = path ? fopen(path, "wb") : NULL;
				if (f)
				{
					const size_t size = (size_t)gdi->height * gdi->stride;
					fwrite(gdi->primary_buffer, 1, size, f);
					fclose(f);
					srdp_log(2, "raw framebuffer dumped at frame %ld to %s (%dx%d, stride %u)",
					         n, path, gdi->width, gdi->height, (unsigned)gdi->stride);
				}
				else
					srdp_log(4, "raw dump failed: %s", path ? path : "(null)");
			}
		}

		if (n == 1)
			srdp_log(2, "first frame: %dx%d at %d,%d (stride %u)", x1 - x0, y1 - y0, x0, y0,
			         (unsigned)gdi->stride);
		else if ((n % 300) == 0)
			srdp_log(1, "frames received: %ld", n);
	}
	return TRUE;
}

static BOOL srdp_desktop_resize(rdpContext* context)
{
	rdpGdi* gdi = context->gdi;
	rdpSettings* settings = context->settings;
	if (!gdi || !settings)
		return FALSE;

	const UINT32 w = freerdp_settings_get_uint32(settings, FreeRDP_DesktopWidth);
	const UINT32 h = freerdp_settings_get_uint32(settings, FreeRDP_DesktopHeight);

	if (!gdi_resize(gdi, w, h))
		return FALSE;

	srdp_log(2, "desktop resize: %ux%u", (unsigned)w, (unsigned)h);

	if (g_size_cb)
		g_size_cb(g_user, (int32_t)w, (int32_t)h);
	return TRUE;
}

/* ------------------------------------------------------------------ */
/* remote pointer (cursor)                                             */
/*                                                                     */
/* The client core routes pointer updates through the rdpGraphics      */
/* Pointer prototype (the same extension point the official Windows    */
/* client uses): New is called once per shape, Set on every switch,    */
/* Free when the cache entry is replaced. We convert each shape to     */
/* BGRA32 here so the managed side does not need FreeRDP colour        */
/* conversion logic.                                                   */
/* ------------------------------------------------------------------ */

enum
{
	SRDP_CURSOR_HIDDEN = 0,
	SRDP_CURSOR_DEFAULT = 1,
	SRDP_CURSOR_BITMAP = 2
};

typedef struct
{
	rdpPointer pointer; /* must be first: the core allocates this by size */
	BYTE* bgra;
	UINT32 bgra_len;
} srdpPointer;

static void srdp_pointer_reset(srdpPointer* p)
{
	if (!p)
		return;
	free(p->bgra);
	p->bgra = NULL;
	p->bgra_len = 0;
}

static BOOL srdp_pointer_new(rdpContext* context, rdpPointer* pointer)
{
	srdpPointer* p = (srdpPointer*)pointer;
	if (!p)
		return FALSE;

	srdp_pointer_reset(p);

	const UINT32 w = pointer->width;
	const UINT32 h = pointer->height;
	/* large pointers are capped at 384x384 by the protocol; ignore garbage */
	if (w == 0 || h == 0 || w > 512 || h > 512)
	{
		srdp_log(3, "pointer: ignoring invalid shape %ux%u", (unsigned)w, (unsigned)h);
		return TRUE;
	}

	const UINT32 stride = w * 4;
	const size_t size = (size_t)stride * h;
	BYTE* bgra = (BYTE*)malloc(size);
	if (!bgra)
		return FALSE;

	rdpGdi* gdi = context ? context->gdi : NULL;
	const gdiPalette* palette = gdi ? &gdi->palette : NULL;

	if (!freerdp_image_copy_from_pointer_data(bgra, PIXEL_FORMAT_BGRA32, stride, 0, 0, w, h,
	                                          pointer->xorMaskData, pointer->lengthXorMask,
	                                          pointer->andMaskData, pointer->lengthAndMask,
	                                          pointer->xorBpp, palette))
	{
		free(bgra);
		srdp_log(3, "pointer: failed to convert %ux%u xorBpp=%u", (unsigned)w, (unsigned)h,
		         (unsigned)pointer->xorBpp);
		return FALSE;
	}

	p->bgra = bgra;
	p->bgra_len = (UINT32)size;
	srdp_log(1, "pointer: shape %ux%u hotspot %u,%u xorBpp=%u", (unsigned)w, (unsigned)h,
	         (unsigned)pointer->xPos, (unsigned)pointer->yPos, (unsigned)pointer->xorBpp);
	return TRUE;
}

static void srdp_pointer_free(rdpContext* context, rdpPointer* pointer)
{
	WINPR_UNUSED(context);
	srdp_pointer_reset((srdpPointer*)pointer);
}

static BOOL srdp_pointer_set(rdpContext* context, rdpPointer* pointer)
{
	WINPR_UNUSED(context);

	const srdp_cursor_cb cb = g_cursor_cb;
	if (!cb)
		return TRUE;

	const srdpPointer* p = (const srdpPointer*)pointer;
	if (p && p->bgra && p->bgra_len > 0)
		cb(g_user, SRDP_CURSOR_BITMAP, (int32_t)pointer->width, (int32_t)pointer->height,
		   (int32_t)pointer->xPos, (int32_t)pointer->yPos, p->bgra);
	else
		cb(g_user, SRDP_CURSOR_DEFAULT, 0, 0, 0, 0, NULL);
	return TRUE;
}

static BOOL srdp_pointer_set_null(rdpContext* context)
{
	WINPR_UNUSED(context);
	const srdp_cursor_cb cb = g_cursor_cb;
	if (cb)
		cb(g_user, SRDP_CURSOR_HIDDEN, 0, 0, 0, 0, NULL);
	return TRUE;
}

static BOOL srdp_pointer_set_default(rdpContext* context)
{
	WINPR_UNUSED(context);
	const srdp_cursor_cb cb = g_cursor_cb;
	if (cb)
		cb(g_user, SRDP_CURSOR_DEFAULT, 0, 0, 0, 0, NULL);
	return TRUE;
}

static BOOL srdp_pointer_set_position(rdpContext* context, UINT32 x, UINT32 y)
{
	WINPR_UNUSED(context);
	WINPR_UNUSED(x);
	WINPR_UNUSED(y);
	return TRUE; /* server-side pointer warping is out of scope */
}

static void srdp_register_pointer(rdpContext* context)
{
	if (!context || !context->graphics || !g_cursor_cb)
		return;

	rdpPointer pointer = { 0 };
	pointer.size = sizeof(srdpPointer);
	pointer.New = srdp_pointer_new;
	pointer.Free = srdp_pointer_free;
	pointer.Set = srdp_pointer_set;
	pointer.SetNull = srdp_pointer_set_null;
	pointer.SetDefault = srdp_pointer_set_default;
	pointer.SetPosition = srdp_pointer_set_position;
	graphics_register_pointer(context->graphics, &pointer);
	srdp_log(2, "remote pointer: enabled");
}

/* ------------------------------------------------------------------ */
/* channel events: the frontend MUST subscribe these (like wfreerdp does),
 * otherwise GFX/DISP/etc. interfaces are never wired into GDI and no frames
 * arrive even though the channels open. */
/* ------------------------------------------------------------------ */

static void srdp_on_channel_connected(void* context, const ChannelConnectedEventArgs* e)
{
	if (!context || !e)
		return;

	srdp_log(2, "channel connected: %s", e->name);
	const int32_t capability = srdp_channel_capability(e->name);
	if (capability)
		srdp_update_capability(capability, 1);
	if (strcmp(e->name, "cliprdr") == 0)
		srdp_clipboard_attach((CliprdrClientContext*)e->pInterface);
	if (strcmp(e->name, DISP_DVC_CHANNEL_NAME) == 0)
		srdp_display_attach((DispClientContext*)e->pInterface);
	/* wires rdpgfx -> gdi_graphics_pipeline_init, geometry, video, ... */
	freerdp_client_OnChannelConnectedEventHandler(context, e);
}

static void srdp_on_channel_disconnected(void* context, const ChannelDisconnectedEventArgs* e)
{
	if (!context || !e)
		return;

	srdp_log(2, "channel disconnected: %s", e->name);
	const int32_t capability = srdp_channel_capability(e->name);
	if (capability)
		srdp_update_capability(capability, 0);
	if (strcmp(e->name, "cliprdr") == 0)
	{
		srdp_update_capability(SRDP_CAP_CLIPBOARD_VERIFIED, 0);
		srdp_clipboard_detach();
	}
	if (strcmp(e->name, DISP_DVC_CHANNEL_NAME) == 0)
		srdp_display_detach();
	freerdp_client_OnChannelDisconnectedEventHandler(context, e);
}

/* ------------------------------------------------------------------ */
/* instance callbacks                                                  */
/* ------------------------------------------------------------------ */

static BOOL srdp_authenticate(freerdp* instance, char** username, char** password, char** domain)
{
	/* Provide the credentials from the config copy (allocated with malloc,
	 * FreeRDP takes ownership). */
	WINPR_UNUSED(instance);
	*username = srdp_strdup(g_username ? g_username : "");
	*password = srdp_strdup(g_password ? g_password : "");
	*domain = srdp_strdup(g_domain ? g_domain : "");
	return (*username && *password && *domain);
}

static DWORD srdp_verify_certificate(freerdp* instance, const char* host, UINT16 port,
                                     const char* common_name, const char* subject,
                                     const char* issuer, const char* fingerprint, DWORD flags)
{
	WINPR_UNUSED(instance);
	WINPR_UNUSED(host);
	WINPR_UNUSED(port);
	WINPR_UNUSED(common_name);
	WINPR_UNUSED(subject);
	WINPR_UNUSED(issuer);
	WINPR_UNUSED(fingerprint);
	WINPR_UNUSED(flags);
	return 1; /* accept */
}

/* FreeRDP calls this instead of the client_cli prompt when a stored
 * certificate no longer matches the one presented by the server. Without an
 * application callback it would print the question and read stdin, which a GUI
 * app never sees. The managed side blocks on the UI thread here on purpose:
 * the connection cannot continue until the user decides. */
static DWORD srdp_verify_changed_certificate(freerdp* instance, const char* host, UINT16 port,
                                             const char* common_name, const char* subject,
                                             const char* issuer, const char* new_fingerprint,
                                             const char* old_subject, const char* old_issuer,
                                             const char* old_fingerprint, DWORD flags)
{
	WINPR_UNUSED(instance);
	WINPR_UNUSED(common_name);
	WINPR_UNUSED(flags);

	if (!g_cert_cb)
	{
		/* No UI attached (SmokeTest, old callers): keep the historical behaviour
		 * and accept the change. */
		srdp_log(2, "certificate changed for %s:%u, accepting (no handler)", host ? host : "?",
		         (unsigned)port);
		return 1;
	}

	srdp_log(2, "certificate changed for %s:%u, asking the user", host ? host : "?",
	         (unsigned)port);

	const int32_t decision = g_cert_cb(g_user, host, (int32_t)port, subject ? subject : "",
	                                   issuer ? issuer : "", new_fingerprint ? new_fingerprint : "",
	                                   old_subject ? old_subject : "",
	                                   old_issuer ? old_issuer : "",
	                                   old_fingerprint ? old_fingerprint : "");

	if (decision <= 0)
	{
		srdp_log(2, "certificate rejected by the user");
		return 0;
	}
	if (decision >= 2)
	{
		srdp_log(2, "certificate accepted for this session only");
		return 2;
	}
	srdp_log(2, "certificate accepted and stored");
	return 1;
}

static BOOL srdp_apply_gfx(rdpSettings* settings)
{
	const int32_t mode = g_gfx_mode;
	if (!freerdp_settings_set_bool(settings, FreeRDP_SupportGraphicsPipeline, mode != 0))
		return FALSE;

	if (mode == 0)
	{
		srdp_log(2, "gfx pipeline: disabled");
		return TRUE;
	}

	if (!freerdp_settings_set_bool(settings, FreeRDP_GfxProgressive, TRUE))
		return FALSE;
	if (!freerdp_settings_set_bool(settings, FreeRDP_GfxProgressiveV2, TRUE))
		return FALSE;

#ifdef WITH_GFX_H264
	const BOOL h264 = (mode >= 2);
	if (!freerdp_settings_set_bool(settings, FreeRDP_GfxH264, h264))
		return FALSE;
	if (!freerdp_settings_set_bool(settings, FreeRDP_GfxAVC444, mode >= 3))
		return FALSE;
	if (!freerdp_settings_set_bool(settings, FreeRDP_GfxAVC444v2, mode >= 3))
		return FALSE;
#else
	if (mode >= 2)
		srdp_log(3, "gfx: H.264/AVC not compiled in, using progressive");
#endif

	srdp_log(2, "gfx pipeline: %s",
	         mode >= 3 ? "avc444" : (mode == 2 ? "avc420" : "progressive"));
	return TRUE;
}

static BOOL srdp_pre_connect(freerdp* instance)
{
	rdpSettings* settings = instance->context->settings;
	WINPR_ASSERT(settings);

	if (g_cert_store_ready &&
	    !freerdp_settings_set_string(settings, FreeRDP_ConfigPath, g_cert_store_root))
		return FALSE;

	UINT32 maxw = 0;
	UINT32 maxh = 0;
	INT32 minx = INT32_MAX;
	INT32 miny = INT32_MAX;
	INT32 maxx = INT32_MIN;
	INT32 maxy = INT32_MIN;

	for (UINT32 i = 0; i < g_monitor_count; i++)
	{
		const rdpMonitor* m = &g_monitors[i];
		if (m->x < minx)
			minx = m->x;
		if (m->y < miny)
			miny = m->y;
		if (m->x + m->width > maxx)
			maxx = m->x + m->width;
		if (m->y + m->height > maxy)
			maxy = m->y + m->height;
	}
	if (g_monitor_count == 0)
	{
		minx = miny = 0;
		maxx = 1280;
		maxy = 720;
		g_monitor_count = 0;
	}

	for (UINT32 i = 0; i < g_monitor_count; i++)
	{
		const rdpMonitor* m = &g_monitors[i];
		srdp_log(2, "monitor[%u]: %dx%d at %d,%d%s", i, (int)m->width, (int)m->height, (int)m->x,
		         (int)m->y, m->is_primary ? " (primary)" : "");
	}
	srdp_log(2, "virtual desktop: %dx%d", (int)(maxx - minx), (int)(maxy - miny));

	if (!freerdp_settings_set_string(settings, FreeRDP_ServerHostname, g_host))
		return FALSE;
	if (!freerdp_settings_set_uint32(settings, FreeRDP_ServerPort, (UINT32)g_port))
		return FALSE;
	if (!freerdp_settings_set_uint32(settings, FreeRDP_DesktopWidth, (UINT32)(maxx - minx)))
		return FALSE;
	if (!freerdp_settings_set_uint32(settings, FreeRDP_DesktopHeight, (UINT32)(maxy - miny)))
		return FALSE;
	if (!freerdp_settings_set_uint32(settings, FreeRDP_ColorDepth, (UINT32)g_color_depth))
		return FALSE;
	if (!freerdp_settings_set_bool(settings, FreeRDP_AutoReconnectionEnabled, TRUE))
		return FALSE;
	const BOOL live_layout = g_enable_live_layout != 0;
	if (!freerdp_settings_set_bool(settings, FreeRDP_SupportDisplayControl, live_layout))
		return FALSE;
	if (!freerdp_settings_set_bool(settings, FreeRDP_DynamicResolutionUpdate, live_layout))
		return FALSE;
	/* Dynamic monitor add/remove needs multimon negotiation from the start. */
	const BOOL multimon = live_layout || g_monitor_count > 1;
	if (!freerdp_settings_set_bool(settings, FreeRDP_UseMultimon, multimon))
		return FALSE;
	if (!freerdp_settings_set_bool(settings, FreeRDP_ForceMultimon, multimon))
		return FALSE;
	srdp_log(2, "live display topology: %s (multimon=%d)", live_layout ? "enabled" : "disabled",
	         multimon ? 1 : 0);
	/* Do not let FreeRDP tunnel RDP through HTTPS_PROXY (it stalls the stream and
	 * disables UDP multitransport). Clearing the env vars keeps ProxyType=NONE. */
	srdp_unset_env("HTTPS_PROXY");
	srdp_unset_env("https_proxy");
	srdp_unset_env("HTTP_PROXY");
	srdp_unset_env("http_proxy");
	if (!freerdp_settings_set_uint32(settings, FreeRDP_ProxyType, PROXY_TYPE_NONE))
		return FALSE;
	srdp_log(2, "proxy disabled for RDP (env cleared, PROXY_TYPE_NONE)");
	if (!freerdp_settings_set_bool(settings, FreeRDP_RedirectClipboard, g_enable_clipboard != 0))
		return FALSE;
	if (!freerdp_settings_set_bool(settings, FreeRDP_AudioPlayback, g_enable_audio != 0))
		return FALSE;
	if (!freerdp_settings_set_bool(settings, FreeRDP_AudioCapture, g_enable_microphone != 0))
		return FALSE;

	/* Audio playback: register the rdpsnd channel with an explicit subsystem so the
	 * winmm backend (waveOut -> WASAPI) is used instead of the silent "fake" stub.
	 * freerdp_client_add_*_channel deduplicates, so the auto-added (argument-less)
	 * entries from freerdp_client_load_addins will not override these. */
	if (g_enable_audio)
	{
		const char* params[] = { "rdpsnd", srdp_audio_backend() };
		if (!freerdp_client_add_static_channel(settings, 2, params))
			return FALSE;
		if (!freerdp_client_add_dynamic_channel(settings, 2, params))
			return FALSE;
		srdp_log(2, "audio: rdpsnd %s (playback enabled)", srdp_audio_backend());
	}
	else
	{
		freerdp_client_del_static_channel(settings, "rdpsnd");
		freerdp_client_del_dynamic_channel(settings, "rdpsnd");
		srdp_log(2, "audio: disabled");
	}

	/* Microphone capture (audin channel, winmm backend). Off by default: many
	 * servers disable audio capture by policy. */
	if (g_enable_microphone)
	{
		const char* params[] = { "audin", srdp_audio_backend() };
		if (!freerdp_client_add_dynamic_channel(settings, 2, params))
			return FALSE;
		srdp_log(2, "microphone: audin %s (capture enabled)", srdp_audio_backend());
	}
	else
	{
		freerdp_client_del_dynamic_channel(settings, "audin");
		freerdp_client_del_dynamic_channel(settings, "ainput");
	}

	if (!freerdp_settings_set_uint32(settings, FreeRDP_FrameAcknowledge, (UINT32)g_frame_ack))
		return FALSE;

	/* The GFX pipeline (and therefore H.264/AVC444) is disabled by default for a
	 * client unless the cmdline parser runs with its defaults. Enable the mode
	 * selected by the quality profile. */
	if (!srdp_apply_gfx(settings))
		return FALSE;

	/* Server-side visual effects / performance flags (sent in Client Info). */
	if (!freerdp_settings_set_bool(settings, FreeRDP_DisableWallpaper, g_disable_wallpaper != 0))
		return FALSE;
	if (!freerdp_settings_set_bool(settings, FreeRDP_DisableFullWindowDrag,
	                               g_disable_full_window_drag != 0))
		return FALSE;
	if (!freerdp_settings_set_bool(settings, FreeRDP_DisableMenuAnims, g_disable_menu_anims != 0))
		return FALSE;
	if (!freerdp_settings_set_bool(settings, FreeRDP_DisableThemes, g_disable_themes != 0))
		return FALSE;
	if (!freerdp_settings_set_bool(settings, FreeRDP_AllowFontSmoothing,
	                               g_allow_font_smoothing != 0))
		return FALSE;
	if (!freerdp_settings_set_bool(settings, FreeRDP_AllowDesktopComposition,
	                               g_allow_desktop_composition != 0))
		return FALSE;

	if (g_connection_type > 0 &&
	    !freerdp_settings_set_uint32(settings, FreeRDP_ConnectionType, (UINT32)g_connection_type))
		return FALSE;
	if (!freerdp_settings_set_bool(settings, FreeRDP_NetworkAutoDetect,
	                               g_network_auto_detect != 0))
		return FALSE;

	if (!freerdp_settings_set_bool(settings, FreeRDP_SupportMultitransport, g_enable_udp != 0))
		return FALSE;
#ifdef SRDP_HAS_MULTITRANSPORT_UDP
	if (!freerdp_settings_set_bool(settings, FreeRDP_SupportMultitransportUdp, g_enable_udp != 0))
		return FALSE;
#endif
	srdp_log(2, "multitransport udp: %s", g_enable_udp ? "enabled" : "disabled");

	if (!g_enable_clipboard)
	{
		freerdp_dynamic_channel_collection_del(settings, "cliprdr");
		freerdp_static_channel_collection_del(settings, "cliprdr");
	}

	/* log active dynamic channels (only if any are registered at this point) */
	{
		const size_t count = freerdp_settings_get_uint32(settings, FreeRDP_DynamicChannelArraySize);
		if (count > 0)
		{
			char list[512] = { 0 };
			for (size_t i = 0; i < count && i < 32; i++)
			{
				const ADDIN_ARGV* arg = freerdp_settings_get_pointer_array(
				    settings, FreeRDP_DynamicChannelArray, i);
				if (!arg || !arg->argv || !arg->argv[0])
					break;
				if (list[0])
					strncat(list, ",", sizeof(list) - strlen(list) - 1);
				strncat(list, arg->argv[0], sizeof(list) - strlen(list) - 1);
			}
			srdp_log(2, "dynamic channels: %s", list[0] ? list : "(none)");
		}
	}
	/* Support a desktop larger than any single local monitor. */
	if (!freerdp_settings_set_bool(settings, FreeRDP_Fullscreen, TRUE))
		return FALSE;

	/* monitor layout (client -> server) */
	rdpMonitor* mons = NULL;
	UINT32 count = g_monitor_count;
	if (count == 0)
	{
		mons = (rdpMonitor*)calloc(1, sizeof(rdpMonitor));
		if (!mons)
			return FALSE;
		mons->x = 0;
		mons->y = 0;
		mons->width = 1280;
		mons->height = 720;
		mons->is_primary = TRUE;
		mons->orig_screen = 0;
		count = 1;
	}
	else
	{
		mons = (rdpMonitor*)calloc(count, sizeof(rdpMonitor));
		if (!mons)
			return FALSE;
		memcpy(mons, g_monitors, count * sizeof(rdpMonitor));
	}

	if (!freerdp_settings_set_monitor_def_array_sorted(settings, mons, count))
	{
		free(mons);
		return FALSE;
	}
	free(mons);
	return TRUE;
}

static BOOL srdp_post_connect(freerdp* instance)
{
	rdpContext* context = instance->context;

	if (!gdi_init(instance, PIXEL_FORMAT_BGRX32))
		return FALSE;

	/* our frame hooks override the (already installed) gdi hooks */
	context->update->BeginPaint = srdp_begin_paint;
	context->update->EndPaint = srdp_end_paint;
	context->update->DesktopResize = srdp_desktop_resize;

	/* remote cursor shapes (no-op when the managed side did not ask for them) */
	srdp_register_pointer(context);

	if (g_size_cb)
		g_size_cb(g_user, context->gdi->width, context->gdi->height);

	srdp_log(2, "session established, framebuffer %dx%d, bpp=%u", (int)context->gdi->width,
	         (int)context->gdi->height, 32);
	return TRUE;
}

static void srdp_post_disconnect(freerdp* instance)
{
	if (!instance || !instance->context)
		return;
	srdp_log(2, "post_disconnect");
	gdi_free(instance);
	notify_state(SRDP_STATE_DISCONNECTED, srdp_disconnect_reason(instance));
}

static int srdp_logon_error_info(freerdp* instance, UINT32 data, UINT32 type)
{
	WINPR_UNUSED(instance);
	WINPR_UNUSED(data);
	WINPR_UNUSED(type);
	return 1;
}

static BOOL srdp_client_new(freerdp* instance, rdpContext* context)
{
	if (!instance || !context)
		return FALSE;

	instance->PreConnect = srdp_pre_connect;
	instance->PostConnect = srdp_post_connect;
	instance->PostDisconnect = srdp_post_disconnect;
	instance->LogonErrorInfo = srdp_logon_error_info;
	instance->Authenticate = srdp_authenticate;
	instance->VerifyCertificateEx = srdp_verify_certificate;
	instance->VerifyChangedCertificateEx = srdp_verify_changed_certificate;

	/* required: without these the GFX pipeline opens but never renders */
	PubSub_SubscribeChannelConnected(instance->context->pubSub, srdp_on_channel_connected);
	PubSub_SubscribeChannelDisconnected(instance->context->pubSub, srdp_on_channel_disconnected);

	WINPR_UNUSED(context);
	return TRUE;
}

static void srdp_client_free(freerdp* instance, rdpContext* context)
{
	if (!instance || !instance->context)
		return;
	PubSub_UnsubscribeChannelConnected(instance->context->pubSub, srdp_on_channel_connected);
	PubSub_UnsubscribeChannelDisconnected(instance->context->pubSub, srdp_on_channel_disconnected);
	WINPR_UNUSED(context);
}

/* ------------------------------------------------------------------ */
/* main loop thread                                                    */
/* ------------------------------------------------------------------ */

static DWORD WINAPI srdp_thread_proc(LPVOID arg)
{
	freerdp* instance = (freerdp*)arg;
	DWORD result = 0;

	srdp_log(2, "rdp thread started");
	notify_state(SRDP_STATE_CONNECTING, NULL);

	if (!freerdp_connect(instance))
	{
		result = freerdp_get_last_error(instance->context);
		srdp_log(4, "freerdp_connect failed, error=0x%08x", (unsigned)result);
		g_last_error_info = freerdp_error_info(instance);
		notify_state(SRDP_STATE_ERROR, srdp_disconnect_reason(instance));
		return result;
	}

	notify_state(SRDP_STATE_CONNECTED, NULL);
	InterlockedExchange(&g_connected, 1);

	srdp_log(2, "entering event loop");

	ULONGLONG last_metrics_sample = 0;
	for (;;)
	{
		while (!freerdp_shall_disconnect_context(instance->context) &&
		       srdp_atomic_load(&g_run) && !srdp_atomic_load(&g_reconnect_requested))
		{
			HANDLE handles[MAXIMUM_WAIT_OBJECTS] = { 0 };
			const DWORD nCount = freerdp_get_event_handles(instance->context, handles,
			                                               ARRAYSIZE(handles));
			if (nCount == 0)
			{
				srdp_log(4, "freerdp_get_event_handles returned 0");
				break;
			}

			const DWORD status = WaitForMultipleObjects(nCount, handles, FALSE, 100);
			if (status == WAIT_FAILED)
			{
				srdp_log(4, "WaitForMultipleObjects failed, gle=%lu", GetLastError());
				break;
			}

			const ULONGLONG tick = GetTickCount64();
			if (!freerdp_check_event_handles(instance->context))
			{
				const UINT32 err = freerdp_get_last_error(instance->context);
				srdp_log(4, "freerdp_check_event_handles failed, error=0x%08x", (unsigned)err);
				g_last_error_info = freerdp_error_info(instance);
				notify_state(SRDP_STATE_ERROR, srdp_disconnect_reason(instance));
				break;
			}

			srdp_clipboard_pump();
			srdp_display_pump(instance);
			if (tick - last_metrics_sample >= 1000)
			{
				srdp_metrics_sample(instance->context);
				last_metrics_sample = tick;
			}

			const ULONGLONG elapsed = GetTickCount64() - tick;
			if (elapsed > 500)
				srdp_log(3, "event handling took %llu ms (decode/processing stall)", elapsed);
		}

		if (InterlockedExchange(&g_reconnect_requested, 0) == 1 &&
		    srdp_atomic_load(&g_run) == 1)
		{
			InterlockedExchange(&g_connected, 0);
			g_last_error_info = 0;
			notify_state(SRDP_STATE_CONNECTING, "reconnecting");
			srdp_log(2, "reconnect: requesting");

			if (freerdp_reconnect(instance))
			{
				InterlockedExchange(&g_connected, 1);
				notify_state(SRDP_STATE_CONNECTED, NULL);
				srdp_log(2, "reconnect: success");
				continue;
			}

			result = freerdp_get_last_error(instance->context);
			g_last_error_info = freerdp_error_info(instance);
			srdp_log(4, "reconnect: failed, error=0x%08x", (unsigned)result);
			if (srdp_atomic_load(&g_run) == 1)
				notify_state(SRDP_STATE_ERROR, srdp_disconnect_reason(instance));
		}

		break;
	}

	InterlockedExchange(&g_connected, 0);
	srdp_log(2, "leaving event loop: shall_disconnect=%d run=%ld last_error=0x%08x",
	         freerdp_shall_disconnect_context(instance->context) ? 1 : 0,
	         srdp_atomic_load(&g_run), (unsigned)freerdp_get_last_error(instance->context));

	g_last_error_info = freerdp_error_info(instance);
	srdp_log(2, "disconnect: %s, last_error=0x%08x, errorInfo=0x%08x (%s)",
	         (srdp_atomic_load(&g_run) == 0) ? "stop requested" : "connection ended",
	         (unsigned)freerdp_get_last_error(instance->context), (unsigned)g_last_error_info,
	         srdp_disconnect_reason(instance));
	freerdp_disconnect(instance);
	return result;
}

/* ------------------------------------------------------------------ */
/* exported API                                                        */
/* ------------------------------------------------------------------ */

SRDP_API int srdp_start(const srdp_config* cfg)
{
	if (InterlockedCompareExchange(&g_run, 1, 0) == 1)
		return SRDP_ERR_BUSY;

	if (!cfg || !cfg->host || !cfg->host[0])
		return SRDP_ERR_PARAM;

	g_port = (cfg->port > 0 && cfg->port <= 65535) ? (UINT16)cfg->port : 3389;

	free(g_host);
	free(g_username);
	free(g_password);
	free(g_domain);
	free(g_monitors);
	g_host = srdp_strdup(cfg->host);
	g_username = srdp_strdup(cfg->username ? cfg->username : "");
	g_password = srdp_strdup(cfg->password ? cfg->password : "");
	g_domain = srdp_strdup(cfg->domain ? cfg->domain : "");

	g_monitor_count = (UINT32)cfg->monitor_count;
	if (g_monitor_count > 0)
	{
		if (g_monitor_count > 16)
			g_monitor_count = 16;
		g_monitors = (rdpMonitor*)calloc(g_monitor_count, sizeof(rdpMonitor));
		for (UINT32 i = 0; i < g_monitor_count; i++)
		{
			const int32_t* src = &cfg->monitors[i * 6];
			rdpMonitor* m = &g_monitors[i];
			m->x = src[0];
			m->y = src[1];
			m->width = src[2];
			m->height = src[3];
			m->is_primary = (src[4] != 0) ? TRUE : FALSE;
			m->orig_screen = (UINT32)src[5];
		}
	}

	g_user = cfg->user;
	g_frame_cb = cfg->on_frame;
	g_size_cb = cfg->on_size;
	g_state_cb = cfg->on_state;
	g_log_cb = cfg->on_log;
	g_cursor_cb = cfg->on_cursor;
	g_cert_cb = cfg->on_certificate_changed;
	g_cap_cb = cfg->on_capabilities;
	g_clipboard_text_cb = cfg->on_clipboard_text;
	g_display_result_cb = cfg->on_display_result;
	InterlockedExchange(&g_capabilities, 0);
	g_log_level = (cfg->log_level >= 0 && cfg->log_level <= 5) ? cfg->log_level : 2;
	srdp_resolve_cert_store();
	g_enable_audio = cfg->enable_audio;
	g_enable_microphone = (cfg->enable_microphone != 0) ? 1 : 0;
	g_enable_clipboard = (cfg->enable_clipboard == 0) ? 0 : 1;
	g_enable_udp = (cfg->enable_udp != 0) ? 1 : 0;
	g_frame_ack = (cfg->frame_ack >= 0 && cfg->frame_ack <= 16) ? cfg->frame_ack : 2;
	g_enable_gfx = (cfg->enable_gfx == 0) ? 0 : 1;
	g_enable_live_layout = (cfg->enable_live_layout != 0) ? 1 : 0;

	/* New callers set color_depth; old ones leave it 0 and keep the legacy behaviour. */
	const BOOL legacy_quality = (cfg->color_depth == 0);
	g_color_depth = legacy_quality ? 32 : ((cfg->color_depth == 16) ? 16 : 32);
	if (legacy_quality)
	{
		g_gfx_mode = g_enable_gfx ? 3 : 0;
		g_disable_wallpaper = 0;
		g_disable_full_window_drag = 0;
		g_disable_menu_anims = 0;
		g_disable_themes = 0;
		g_allow_font_smoothing = 1;
		g_allow_desktop_composition = 1;
		g_connection_type = 0;
		g_network_auto_detect = 0;
	}
	else
	{
		g_gfx_mode = (cfg->gfx_mode >= 0 && cfg->gfx_mode <= 3) ? cfg->gfx_mode : 3;
		g_disable_wallpaper = (cfg->disable_wallpaper != 0) ? 1 : 0;
		g_disable_full_window_drag = (cfg->disable_full_window_drag != 0) ? 1 : 0;
		g_disable_menu_anims = (cfg->disable_menu_anims != 0) ? 1 : 0;
		g_disable_themes = (cfg->disable_themes != 0) ? 1 : 0;
		g_allow_font_smoothing = (cfg->allow_font_smoothing != 0) ? 1 : 0;
		g_allow_desktop_composition = (cfg->allow_desktop_composition != 0) ? 1 : 0;
		g_connection_type =
		    (cfg->connection_type >= 0 && cfg->connection_type <= 7) ? cfg->connection_type : 0;
		g_network_auto_detect = (cfg->network_auto_detect != 0) ? 1 : 0;
	}

	srdp_logger_init();

	srdp_log(2, "start: host=%s port=%u user=%s domain=%s monitors=%u", g_host, g_port,
	         (g_username && g_username[0]) ? g_username : "(none)",
	         (g_domain && g_domain[0]) ? g_domain : "(none)", (unsigned)g_monitor_count);
	srdp_log(2, "quality: depth=%d gfx=%d frameAck=%d udp=%d audio=%d clipboard=%d effects=%s",
	         (int)g_color_depth, (int)g_gfx_mode, (int)g_frame_ack, (int)g_enable_udp,
	         (int)g_enable_audio, (int)g_enable_clipboard,
	         (g_disable_wallpaper || g_disable_full_window_drag || g_disable_menu_anims ||
	          g_disable_themes)
	             ? "reduced"
	             : "full");

	if (!g_initialized)
	{
		InitializeCriticalSection(&g_lock);
		InitializeCriticalSection(&g_clipboard_lock);
		InitializeCriticalSection(&g_display_lock);
		InitializeCriticalSection(&g_metrics_lock);
		g_initialized = 1;
#ifdef _WIN32
		WSADATA wsa;
		if (WSAStartup(MAKEWORD(2, 2), &wsa) != 0)
			return SRDP_ERR_ALLOC;
#endif
	}

	srdp_clipboard_reset();
	srdp_metrics_reset();
	srdp_display_reset();

	InterlockedExchange(&g_connected, 0);
	InterlockedExchange(&g_reconnect_requested, 0);
	g_last_error_info = 0;

	RDP_CLIENT_ENTRY_POINTS entry = { 0 };
	entry.Version = RDP_CLIENT_INTERFACE_VERSION;
	entry.Size = sizeof(RDP_CLIENT_ENTRY_POINTS_V1);
	entry.ContextSize = sizeof(srdpContext);
	entry.ClientNew = srdp_client_new;
	entry.ClientFree = srdp_client_free;
	entry.ClientStart = NULL;
	entry.ClientStop = NULL;

	rdpContext* context = freerdp_client_context_new(&entry);
	if (!context)
		return SRDP_ERR_ALLOC;
	srdp_metrics_init_indexes();
	g_instance = context->instance;

	g_thread = CreateThread(NULL, 0, srdp_thread_proc, g_instance, 0, NULL);
	if (!g_thread)
	{
		freerdp_client_context_free(g_instance->context);
		g_instance = NULL;
		return SRDP_ERR_ALLOC;
	}
	return SRDP_OK;
}

SRDP_API void srdp_stop(void)
{
	srdp_log(2, "stop requested");
	InterlockedExchange(&g_connected, 0);
	InterlockedExchange(&g_reconnect_requested, 0);
	if (InterlockedExchange(&g_run, 0) == 0)
		return;

	freerdp* instance = NULL;
	if (g_initialized)
	{
		EnterCriticalSection(&g_lock);
		instance = g_instance;
		g_instance = NULL;
		LeaveCriticalSection(&g_lock);
	}
	else
	{
		instance = g_instance;
		g_instance = NULL;
	}

	if (instance)
		freerdp_abort_connect_context(instance->context);

	if (g_thread)
	{
		if (WaitForSingleObject(g_thread, 10000) == WAIT_TIMEOUT)
		{
			srdp_log(3, "connect thread is still busy after 10s (certificate prompt?); "
			            "waiting up to 5s more");
			if (WaitForSingleObject(g_thread, 5000) == WAIT_TIMEOUT)
			{
				/* Freeing the context now would let a live thread use freed
				 * memory. Leak it instead: the process is shutting down. */
				srdp_log(4, "connect thread did not exit; leaving its context allocated "
				            "to avoid a use-after-free");
				CloseHandle(g_thread);
				g_thread = NULL;
				notify_state(SRDP_STATE_DISCONNECTED, NULL);
				return;
			}
		}
		CloseHandle(g_thread);
		g_thread = NULL;
	}
	if (instance)
		freerdp_client_context_free(instance->context);

	srdp_clipboard_reset();
	srdp_display_reset();
	srdp_metrics_reset();
	srdp_reset_capabilities();
	notify_state(SRDP_STATE_DISCONNECTED, NULL);
}

SRDP_API int srdp_reconnect(void)
{
	if (srdp_atomic_load(&g_run) != 1)
		return SRDP_ERR_PARAM;
	if (!g_thread || !g_instance)
		return SRDP_ERR_PARAM;
	if (WaitForSingleObject(g_thread, 0) == WAIT_OBJECT_0)
		return SRDP_ERR_PARAM; /* thread already exited: caller does a full restart */
	if (srdp_atomic_load(&g_connected) != 1)
		return SRDP_ERR_BUSY; /* connect/reconnect already in progress */

	InterlockedExchange(&g_reconnect_requested, 1);
	srdp_log(2, "reconnect requested (soft, session kept)");
	return SRDP_OK;
}

SRDP_API void srdp_mouse(uint16_t flags, uint16_t x, uint16_t y)
{
	if (srdp_atomic_load(&g_connected) != 1)
		return;

	EnterCriticalSection(&g_lock);
	freerdp* instance = g_instance;
	if (instance && instance->context && instance->context->input &&
	    instance->context->input->MouseEvent)
		instance->context->input->MouseEvent(instance->context->input, flags, x, y);
	LeaveCriticalSection(&g_lock);
}

SRDP_API void srdp_keyboard(uint16_t flags, uint16_t code)
{
	if (srdp_atomic_load(&g_connected) != 1)
		return;

	EnterCriticalSection(&g_lock);
	freerdp* instance = g_instance;
	if (instance && instance->context && instance->context->input &&
	    instance->context->input->KeyboardEvent)
		instance->context->input->KeyboardEvent(instance->context->input, flags, (UINT8)code);
	LeaveCriticalSection(&g_lock);
}

SRDP_API int32_t srdp_state(void)
{
	return srdp_atomic_load(&g_run);
}

SRDP_API int32_t srdp_capabilities(void)
{
	return (int32_t)srdp_atomic_load(&g_capabilities);
}

SRDP_API int32_t srdp_metrics_get(srdp_metrics* out)
{
	if (!out)
		return SRDP_ERR_PARAM;

	memset(out, 0, sizeof(*out));
	if (!g_initialized || srdp_atomic_load(&g_connected) != 1)
		return 0;

	EnterCriticalSection(&g_metrics_lock);
	*out = g_metrics;
	LeaveCriticalSection(&g_metrics_lock);
	return 1;
}

SRDP_API void srdp_clipboard_set_text(const uint8_t* utf16, int32_t bytes)
{
	if (!g_initialized)
		return;

	EnterCriticalSection(&g_clipboard_lock);
	free(g_clipboard_local);
	g_clipboard_local = NULL;
	g_clipboard_local_size = 0;

	if (utf16 && bytes > 0)
	{
		g_clipboard_local = (uint8_t*)malloc((size_t)bytes);
		if (g_clipboard_local)
		{
			memcpy(g_clipboard_local, utf16, (size_t)bytes);
			g_clipboard_local_size = bytes;
		}
	}

	g_clipboard_dirty = TRUE;
	LeaveCriticalSection(&g_clipboard_lock);

	srdp_log(1, "clipboard: local text %d bytes", bytes);
}

SRDP_API int srdp_set_monitors(const int32_t* monitors, int32_t monitor_count)
{
	if (!g_initialized)
		return SRDP_ERR_PARAM;

	/* monitor_count == 0 cancels a queued layout that has not been sent yet */
	if (monitor_count == 0)
	{
		EnterCriticalSection(&g_display_lock);
		g_display_pending = FALSE;
		free(g_display_pending_monitors);
		g_display_pending_monitors = NULL;
		g_display_pending_count = 0;
		LeaveCriticalSection(&g_display_lock);
		return SRDP_OK;
	}

	if (!monitors || monitor_count < 0 || monitor_count > 16)
		return SRDP_ERR_PARAM;
	if (srdp_atomic_load(&g_connected) != 1)
		return SRDP_ERR_BUSY;

	rdpMonitor* copy = (rdpMonitor*)calloc((size_t)monitor_count, sizeof(rdpMonitor));
	if (!copy)
		return SRDP_ERR_ALLOC;

	for (int32_t i = 0; i < monitor_count; i++)
	{
		const int32_t* src = &monitors[i * 6];
		rdpMonitor* m = &copy[i];
		m->x = src[0];
		m->y = src[1];
		m->width = src[2];
		m->height = src[3];
		m->is_primary = (src[4] != 0) ? TRUE : FALSE;
		m->orig_screen = (UINT32)src[5];
	}

	BOOL supported = FALSE;
	EnterCriticalSection(&g_display_lock);
	supported = (g_disp != NULL) ? TRUE : FALSE;
	if (supported)
	{
		/* Only the newest layout is kept: fast dock/undock sequences collapse. */
		free(g_display_pending_monitors);
		g_display_pending_monitors = copy;
		g_display_pending_count = (UINT32)monitor_count;
		g_display_pending = TRUE;
		copy = NULL;
	}
	LeaveCriticalSection(&g_display_lock);

	free(copy);
	if (!supported)
	{
		srdp_log(2, "display control: layout request rejected, channel not connected");
		return SRDP_ERR_UNSUPPORTED;
	}

	srdp_log(2, "display control: layout queued (%d monitors)", (int)monitor_count);
	return SRDP_OK;
}

SRDP_API void srdp_request_dump(const char* path)
{
	if (!path || !path[0])
		return;
	strncpy(g_dump_req_path, path, sizeof(g_dump_req_path) - 1);
	g_dump_req_path[sizeof(g_dump_req_path) - 1] = '\0';
	InterlockedExchange(&g_dump_req, 1);
}


