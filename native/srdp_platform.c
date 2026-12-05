#include "srdp_platform.h"

#include <errno.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#ifdef _WIN32
#include <direct.h>
#include <windows.h>
#else
#include <dirent.h>
#include <sys/stat.h>
#include <sys/types.h>
#include <unistd.h>
#ifdef __APPLE__
#include <mach-o/dyld.h>
#endif
#endif

static int srdp_ends_with(const char* value, const char* suffix)
{
	if (!value || !suffix)
		return 0;

	const size_t value_len = strlen(value);
	const size_t suffix_len = strlen(suffix);
	return value_len >= suffix_len &&
	       strcmp(value + value_len - suffix_len, suffix) == 0;
}

int srdp_file_exists(const char* path)
{
	if (!path || !path[0])
		return 0;

#ifdef _WIN32
	return GetFileAttributesA(path) != INVALID_FILE_ATTRIBUTES;
#else
	struct stat st;
	return stat(path, &st) == 0;
#endif
}

int srdp_dir_exists(const char* path)
{
	if (!path || !path[0])
		return 0;

#ifdef _WIN32
	const DWORD attr = GetFileAttributesA(path);
	return attr != INVALID_FILE_ATTRIBUTES && (attr & FILE_ATTRIBUTE_DIRECTORY) != 0;
#else
	struct stat st;
	return stat(path, &st) == 0 && S_ISDIR(st.st_mode);
#endif
}

#ifdef _WIN32
int srdp_ensure_dir(const char* path)
{
	char tmp[SRDP_PATH_MAX];
	if (!path || !path[0])
		return 0;
	if (srdp_dir_exists(path))
		return 1;

	const size_t len = strlen(path);
	if (len >= sizeof(tmp))
		return 0;
	memcpy(tmp, path, len + 1);

	/* keep the "C:\" or "\\server" prefix */
	char* start = tmp + 3;
	for (char* p = start; *p; p++)
	{
		if (*p != '\\' && *p != '/')
			continue;

		const char separator = *p;
		*p = '\0';
		if (!srdp_dir_exists(tmp) && !CreateDirectoryA(tmp, NULL) &&
		    GetLastError() != ERROR_ALREADY_EXISTS)
		{
			*p = separator;
			return 0;
		}
		*p = separator;
	}

	return CreateDirectoryA(path, NULL) || GetLastError() == ERROR_ALREADY_EXISTS ||
	       srdp_dir_exists(path);
}
#else
int srdp_ensure_dir(const char* path)
{
	char tmp[SRDP_PATH_MAX];
	if (!path || !path[0])
		return 0;
	if (srdp_dir_exists(path))
		return 1;

	const size_t len = strlen(path);
	if (len >= sizeof(tmp))
		return 0;
	memcpy(tmp, path, len + 1);

	for (char* p = tmp + 1; *p; p++)
	{
		if (*p != '/')
			continue;

		*p = '\0';
		if (mkdir(tmp, 0700) != 0 && errno != EEXIST)
		{
			*p = '/';
			return 0;
		}
		*p = '/';
	}

	if (mkdir(tmp, 0700) != 0 && errno != EEXIST)
		return 0;

	return srdp_dir_exists(tmp);
}
#endif

int srdp_dir_writable(const char* path)
{
	char probe[SRDP_PATH_MAX];
	if (!srdp_ensure_dir(path))
		return 0;

	const int written =
	    snprintf(probe, sizeof(probe), "%s%c.write-test", path, SRDP_PATH_SEP);
	if (written < 0 || (size_t)written >= sizeof(probe))
		return 0;

	FILE* file = fopen(probe, "w");
	if (!file)
		return 0;

	fclose(file);
	remove(probe);
	return 1;
}

#ifdef _WIN32
int srdp_has_pem(const char* dir)
{
	char pattern[SRDP_PATH_MAX];
	WIN32_FIND_DATAA data;

	if (!dir || !dir[0])
		return 0;
	const int written = snprintf(pattern, sizeof(pattern), "%s\\*.pem", dir);
	if (written < 0 || (size_t)written >= sizeof(pattern))
		return 0;

	HANDLE find = FindFirstFileA(pattern, &data);
	if (find == INVALID_HANDLE_VALUE)
		return 0;

	FindClose(find);
	return 1;
}

int srdp_copy_pems(const char* src_dir, const char* dst_dir)
{
	char pattern[SRDP_PATH_MAX];
	WIN32_FIND_DATAA data;
	int copied = 0;

	if (!src_dir || !dst_dir || !src_dir[0] || !dst_dir[0])
		return 0;
	const int written = snprintf(pattern, sizeof(pattern), "%s\\*.pem", src_dir);
	if (written < 0 || (size_t)written >= sizeof(pattern))
		return 0;

	HANDLE find = FindFirstFileA(pattern, &data);
	if (find == INVALID_HANDLE_VALUE)
		return 0;

	do
	{
		if ((data.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
			continue;

		char src[SRDP_PATH_MAX];
		char dst[SRDP_PATH_MAX];
		snprintf(src, sizeof(src), "%s\\%s", src_dir, data.cFileName);
		snprintf(dst, sizeof(dst), "%s\\%s", dst_dir, data.cFileName);
		if (CopyFileA(src, dst, TRUE))
			copied++;
	} while (FindNextFileA(find, &data));

	FindClose(find);
	return copied;
}
#else
int srdp_has_pem(const char* dir)
{
	if (!dir || !dir[0])
		return 0;

	DIR* handle = opendir(dir);
	if (!handle)
		return 0;

	int found = 0;
	struct dirent* entry = NULL;
	while ((entry = readdir(handle)) != NULL)
	{
		if (entry->d_name[0] == '.')
			continue;
		if (srdp_ends_with(entry->d_name, ".pem"))
		{
			found = 1;
			break;
		}
	}

	closedir(handle);
	return found;
}

static int srdp_copy_file(const char* src, const char* dst)
{
	FILE* in = fopen(src, "rb");
	if (!in)
		return 0;

	FILE* out = fopen(dst, "wb");
	if (!out)
	{
		fclose(in);
		return 0;
	}

	char buffer[8192];
	int ok = 1;
	size_t count = 0;
	while ((count = fread(buffer, 1, sizeof(buffer), in)) > 0)
	{
		if (fwrite(buffer, 1, count, out) != count)
		{
			ok = 0;
			break;
		}
	}
	if (ferror(in))
		ok = 0;

	fclose(out);
	fclose(in);
	if (!ok)
		remove(dst);
	return ok;
}

int srdp_copy_pems(const char* src_dir, const char* dst_dir)
{
	DIR* handle = NULL;
	int copied = 0;

	if (!src_dir || !dst_dir || !src_dir[0] || !dst_dir[0])
		return 0;

	handle = opendir(src_dir);
	if (!handle)
		return 0;

	struct dirent* entry = NULL;
	while ((entry = readdir(handle)) != NULL)
	{
		if (entry->d_name[0] == '.')
			continue;
		if (!srdp_ends_with(entry->d_name, ".pem"))
			continue;

		char src[SRDP_PATH_MAX];
		char dst[SRDP_PATH_MAX];
		const int src_written =
		    snprintf(src, sizeof(src), "%s/%s", src_dir, entry->d_name);
		const int dst_written =
		    snprintf(dst, sizeof(dst), "%s/%s", dst_dir, entry->d_name);
		if (src_written < 0 || (size_t)src_written >= sizeof(src) || dst_written < 0 ||
		    (size_t)dst_written >= sizeof(dst))
			continue;

		if (srdp_copy_file(src, dst))
			copied++;
	}

	closedir(handle);
	return copied;
}
#endif

static void srdp_strip_last_separator(char* path)
{
	char* slash = strrchr(path, SRDP_PATH_SEP);
#ifdef _WIN32
	if (!slash)
		slash = strrchr(path, '/');
#endif
	if (slash)
		*slash = '\0';
}

int srdp_exe_dir(char* out, size_t out_size)
{
	char path[SRDP_PATH_MAX];

	if (!out || out_size == 0)
		return 0;

#ifdef _WIN32
	const DWORD len = GetModuleFileNameA(NULL, path, (DWORD)sizeof(path));
	if (len == 0 || len >= sizeof(path))
		return 0;
#elif defined(__APPLE__)
	uint32_t size = (uint32_t)sizeof(path);
	if (_NSGetExecutablePath(path, &size) != 0)
		return 0;
#else
	const ssize_t len = readlink("/proc/self/exe", path, sizeof(path) - 1);
	if (len <= 0 || (size_t)len >= sizeof(path))
		return 0;
	path[len] = '\0';
#endif

	srdp_strip_last_separator(path);
	if (!path[0])
		return 0;

	const size_t dir_len = strlen(path);
	if (dir_len + 1 > out_size)
		return 0;

	memcpy(out, path, dir_len + 1);
	return 1;
}

int srdp_app_data_dir(char* out, size_t out_size)
{
	if (!out || out_size == 0)
		return 0;

#ifdef _WIN32
	const char* base = getenv("APPDATA");
	if (!base || !base[0])
		return 0;
	if (strlen(base) + 1 > out_size)
		return 0;
	strcpy(out, base);
	return 1;
#else
	const char* xdg = getenv("XDG_CONFIG_HOME");
	if (xdg && xdg[0])
	{
		if (strlen(xdg) + 1 > out_size)
			return 0;
		strcpy(out, xdg);
		return 1;
	}

	const char* home = getenv("HOME");
	if (!home || !home[0])
		return 0;

	const int written = snprintf(out, out_size, "%s/.config", home);
	return written > 0 && (size_t)written < out_size;
#endif
}

int srdp_user_data_dir(char* out, size_t out_size)
{
	if (!out || out_size == 0)
		return 0;

#ifdef _WIN32
	const char* base = getenv("APPDATA");
	if (!base || !base[0])
		return 0;
	const int written = snprintf(out, out_size, "%s\\RabbitRDP", base);
#else
	const char* xdg = getenv("XDG_DATA_HOME");
	int written = 0;

	if (xdg && xdg[0])
	{
		written = snprintf(out, out_size, "%s/RabbitRDP", xdg);
	}
	else
	{
		const char* home = getenv("HOME");
		if (!home || !home[0])
			return 0;
		written = snprintf(out, out_size, "%s/.local/share/RabbitRDP", home);
	}
#endif

	if (written < 0 || (size_t)written >= out_size)
		return 0;

	return srdp_ensure_dir(out);
}

void srdp_unset_env(const char* name)
{
	if (!name || !name[0])
		return;

#ifdef _WIN32
	SetEnvironmentVariableA(name, NULL);
#else
	unsetenv(name);
#endif
}

const char* srdp_audio_backend(void)
{
#ifdef _WIN32
	return "sys:winmm";
#else
	return "sys:pulse";
#endif
}

char* srdp_strdup(const char* value)
{
	if (!value)
		value = "";

#ifdef _WIN32
	return _strdup(value);
#else
	return strdup(value);
#endif
}
