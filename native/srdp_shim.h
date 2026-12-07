/* superrdp_shim - thin C wrapper around the FreeRDP 3 client core. */
#ifndef SRDP_SHIM_H
#define SRDP_SHIM_H

#include <stdint.h>

#if defined(_WIN32)
#ifdef SRDP_EXPORTS
#define SRDP_API __declspec(dllexport)
#else
#define SRDP_API __declspec(dllimport)
#endif
#elif defined(__GNUC__) || defined(__clang__)
#define SRDP_API __attribute__((visibility("default")))
#else
#define SRDP_API
#endif

#ifdef __cplusplus
extern "C"
{
#endif

	enum
	{
		SRDP_OK = 0,
		SRDP_ERR_BUSY = -1,
		SRDP_ERR_PARAM = -2,
		SRDP_ERR_ALLOC = -3,
		/* the server or the current session does not support the request */
		SRDP_ERR_UNSUPPORTED = -4,
		/* the request was accepted but the channel failed to send it */
		SRDP_ERR_DISPLAY = -5
	};

	enum
	{
		SRDP_STATE_DISCONNECTED = 0,
		SRDP_STATE_CONNECTING = 1,
		SRDP_STATE_CONNECTED = 2,
		SRDP_STATE_ERROR = 3
	};

	/* Capabilities negotiated for the current session. Printers are reserved
	 * for future rdpdr redirection and stay clear for now. */
	enum
	{
		SRDP_CAP_AUDIO_PLAYBACK = 1 << 0,
		SRDP_CAP_AUDIO_CAPTURE = 1 << 1,
		SRDP_CAP_CLIPBOARD = 1 << 2,
		SRDP_CAP_PRINTERS = 1 << 3,
		/* set after the first successful clipboard data exchange */
		SRDP_CAP_CLIPBOARD_VERIFIED = 1 << 4,
		/* display control channel is connected and the server sent its caps */
		SRDP_CAP_DISPLAY_CONTROL = 1 << 5
	};

	/* callbacks */
	typedef void (*srdp_frame_cb)(void* user, const uint8_t* buffer, int32_t stride, int32_t x,
	                              int32_t y, int32_t w, int32_t h);
	typedef void (*srdp_size_cb)(void* user, int32_t width, int32_t height);
	typedef void (*srdp_state_cb)(void* user, int32_t state, const char* info);
	/* log level matches WinPR WLOG_*: 0 trace, 1 debug, 2 info, 3 warn, 4 error, 5 fatal */
	typedef void (*srdp_log_cb)(void* user, int32_t level, const char* message);

	/* Remote pointer/cursor updates. kind: 0 = hidden, 1 = default arrow, 2 = bitmap.
	 * For kind 2, bgra points at width*height BGRA32 pixels (top-down, alpha
	 * included) and is only valid for the duration of the callback. */
	typedef void (*srdp_cursor_cb)(void* user, int32_t kind, int32_t width, int32_t height,
	                               int32_t hot_x, int32_t hot_y, const uint8_t* bgra);

	/* Server certificate changed since the last connection.
	 * Return 0 to reject the connection, 1 to accept and remember the new
	 * certificate, 2 to accept it for this session only. */
	typedef int32_t (*srdp_cert_cb)(void* user, const char* host, int32_t port,
	                                const char* subject, const char* issuer,
	                                const char* fingerprint, const char* old_subject,
	                                const char* old_issuer, const char* old_fingerprint);

	/* Called on the RDP thread whenever the negotiated capability mask changes. */
	typedef void (*srdp_capabilities_cb)(void* user, int32_t capabilities);

	/* Called on the RDP thread when clipboard text arrives from the server.
	 * utf16 points at UTF-16LE bytes and is valid only during the callback. */
	typedef void (*srdp_clipboard_text_cb)(void* user, const uint8_t* utf16, int32_t bytes);

	/* Called on the RDP thread after a srdp_set_monitors() request has been
	 * processed. result is SRDP_OK or a negative SRDP_ERR_* code; width and
	 * height describe the current remote desktop size (0 when unknown). */
	typedef void (*srdp_display_result_cb)(void* user, int32_t result, int32_t width,
	                                       int32_t height);

	/* Snapshot of the current session's network/graphics metrics. */
	typedef struct
	{
		int32_t rtt_ms;          /* average RTT, base RTT when the average is 0 */
		int32_t rtt_base_ms;
		uint64_t bytes_received; /* cumulative transport bytes */
		uint64_t bytes_sent;
		int32_t bandwidth_kbps;  /* server-reported estimate, 0 until known */
		int32_t udp_active;      /* 1 when a UDP multitransport tunnel is ready */
		uint64_t frames_total;   /* cumulative frame updates delivered to the client */
		uint64_t bytes_graphics; /* cumulative RDPGFX codec payload bytes */
	} srdp_metrics;

	/* monitors: monitor_count * 6 int32: x, y, width, height, isPrimary, origScreen */
	typedef struct
	{
		const char* host;
		int32_t port;
		const char* username;
		const char* password;
		const char* domain;
		int32_t monitor_count;
		const int32_t* monitors;
		int32_t log_level; /* 0..5, default info(2) */
		int32_t enable_audio;     /* 0 default: audio channels often break some servers */
		int32_t enable_microphone; /* 0 default: audin capture, server policy dependent */
		int32_t enable_clipboard; /* 1 default */
		int32_t enable_udp;       /* 1 default: RDP-UDP multitransport when server supports it */
		int32_t frame_ack;        /* 0..N, default 2 (FreeRDP default); 0 disables pacing */
		int32_t enable_gfx;       /* 1 default: GFX pipeline + H.264/AVC444 like mstsc */
		void* user;
		/* called on the RDP thread with a dirty rect of the BGRA framebuffer */
		srdp_frame_cb on_frame;
		/* called when the desktop size is (re)established */
		srdp_size_cb on_size;
		/* state changes: SRDP_STATE_* */
		srdp_state_cb on_state;
		/* log lines (FreeRDP + shim) */
		srdp_log_cb on_log;
		/* remote pointer shape/visibility changes (optional, may be NULL) */
		srdp_cursor_cb on_cursor;
		/* quality profile. color_depth == 0 means "legacy defaults" (old callers). */
		int32_t color_depth;          /* 16 or 32 (default 32) */
		int32_t gfx_mode;             /* 0 off, 1 progressive, 2 avc420, 3 avc444 */
		int32_t disable_wallpaper;
		int32_t disable_full_window_drag;
		int32_t disable_menu_anims;
		int32_t disable_themes;
		int32_t allow_font_smoothing;      /* 1 default */
		int32_t allow_desktop_composition; /* 1 default */
		int32_t connection_type;      /* 0 = FreeRDP default, else CONNECTION_TYPE_* */
		int32_t network_auto_detect;  /* 0/1 */
		/* optional: asked on the RDP thread when the server certificate changed;
		 * NULL keeps the legacy behaviour (accept automatically) */
		srdp_cert_cb on_certificate_changed;
		/* optional: negotiated capabilities changed (may be NULL) */
		srdp_capabilities_cb on_capabilities;
		/* optional: remote clipboard text arrived (may be NULL) */
		srdp_clipboard_text_cb on_clipboard_text;
		/* 1 default: allow display layout changes without reconnecting */
		int32_t enable_live_layout;
		/* optional: result of srdp_set_monitors() (may be NULL) */
		srdp_display_result_cb on_display_result;
	} srdp_config;

	/* Start (only one session per process). Returns SRDP_OK or negative error. */
	SRDP_API int srdp_start(const srdp_config* cfg);

	/* Stop the session, join the thread. Safe to call when not running. */
	SRDP_API void srdp_stop(void);

	/* Soft reconnect: keeps the existing context/auto-reconnect cookie so the
	 * server preserves the display topology and window positions. Returns
	 * SRDP_OK if the request was accepted; SRDP_ERR_BUSY while another
	 * connect/reconnect is in progress. */
	SRDP_API int srdp_reconnect(void);

	/* Input. flags are RDP PTR_FLAGS_* / KBD_FLAGS_*, see <freerdp/constants.h>. */
	SRDP_API void srdp_mouse(uint16_t flags, uint16_t x, uint16_t y);
	SRDP_API void srdp_keyboard(uint16_t flags, uint16_t code);

	SRDP_API int32_t srdp_state(void);

	/* Current negotiated capability mask (SRDP_CAP_*). */
	SRDP_API int32_t srdp_capabilities(void);

	/* Current session metrics. Returns 1 when a connected session snapshot is
	 * available, 0 otherwise (out is zeroed in that case). */
	SRDP_API int32_t srdp_metrics_get(srdp_metrics* out);

	/* Replace the local text advertised to the session. utf16 is UTF-16LE;
	 * NULL/0 clears the local clipboard. Safe to call from another thread. */
	SRDP_API void srdp_clipboard_set_text(const uint8_t* utf16, int32_t bytes);

	/* Request a new monitor layout for the running session. monitors is
	 * monitor_count * 6 int32: x, y, width, height, isPrimary, origScreen.
	 * monitor_count == 0 cancels a queued layout that was not sent yet.
	 * The request is queued and sent on the RDP thread. Returns SRDP_OK when
	 * queued, SRDP_ERR_BUSY when the session is not connected, SRDP_ERR_PARAM
	 * for invalid input and SRDP_ERR_UNSUPPORTED when the display control
	 * channel is not available. The final send result is reported through
	 * on_display_result. Safe to call from another thread. */
	SRDP_API int srdp_set_monitors(const int32_t* monitors, int32_t monitor_count);

	/* request a raw BGRA framebuffer dump (written on the next frame) */
	SRDP_API void srdp_request_dump(const char* path);

#ifdef __cplusplus
}
#endif

#endif /* SRDP_SHIM_H */
