/* The browser helper (nexonic-host) shares the app's download code but never downloads torrents itself: it hands links
 * to the app. These empty versions of the engine's five functions (native/include/nexonic_torrent.h) let it be linked
 * without the engine, which made up most of its size. */
#include <stddef.h>

void *ndm_torrent_create(const char *config_json) { (void)config_json; return NULL; }
char *ndm_torrent_call(void *context, const char *request_json) { (void)context; (void)request_json; return NULL; }
void ndm_torrent_free(char *result) { (void)result; }
void ndm_torrent_destroy(void *context) { (void)context; }
const char *ndm_torrent_version(void) { return ""; }
