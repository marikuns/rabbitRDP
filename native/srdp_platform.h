#ifndef SRDP_PLATFORM_H
#define SRDP_PLATFORM_H

#include <stddef.h>

#ifdef __cplusplus
extern "C"
{
#endif

#ifdef _WIN32
#define SRDP_PATH_MAX 260
#define SRDP_PATH_SEP '\\'
#else
#define SRDP_PATH_MAX 4096
#define SRDP_PATH_SEP '/'
#endif

	/* 1 when the path is an existing directory */
	int srdp_dir_exists(const char* path);
	/* creates the directory and its parents; 1 on success */
	int srdp_ensure_dir(const char* path);
	/* 1 when a probe file can be created in the directory */
	int srdp_dir_writable(const char* path);
	/* 1 when the path exists (file or directory) */
	int srdp_file_exists(const char* path);

	/* 1 when dir contains at least one *.pem file */
	int srdp_has_pem(const char* dir);
	/* copies *.pem from src_dir to dst_dir, returns the number copied */
	int srdp_copy_pems(const char* src_dir, const char* dst_dir);

	/* directory of the running executable; 1 on success */
	int srdp_exe_dir(char* out, size_t out_size);
	/* RabbitRDP per-user data directory (created); 1 on success */
	int srdp_user_data_dir(char* out, size_t out_size);
	/* base directory where FreeRDP keeps its own configuration; 1 on success */
	int srdp_app_data_dir(char* out, size_t out_size);

	/* removes an environment variable (no-op when it is not set) */
	void srdp_unset_env(const char* name);

	/* audio subsystem string passed to the rdpsnd/audin channels */
	const char* srdp_audio_backend(void);

	/* strdup that exists on every supported compiler */
	char* srdp_strdup(const char* value);

#ifdef __cplusplus
}
#endif

#endif /* SRDP_PLATFORM_H */
