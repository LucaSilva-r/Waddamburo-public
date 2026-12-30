// File names on the SD card. Horizon's file system takes a path as UTF-8 but its SD driver doesn't: of names outside
// ASCII it refuses some ("path not found") and makes others that no listing shows again. So they are kept on the card in
// ASCII, each run of such letters as its UTF-16 units in hex between braces ("ジ1" is "{30B8}1"), and read back as they
// were: here for newlib (every open, stat, folder, and the native libraries' files), in shim.c for its own FS calls.
// ponytail: a name longer than 63 such letters doesn't fit the card's 255, and is refused. Files a PC put on the card with
// such names stay out of reach, as they were.
// Self-check on a PC: cc -DNAMES_TEST -o names names.c && ./names
#include <errno.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>

#define NAME_PATH 0x301 // FS_MAX_PATH

static size_t utf8(const char *s, uint32_t *c) { // the letter's length, 0 when it is none
    const uint8_t *p = (const uint8_t *)s;
    size_t n = p[0] < 0x80 ? 1 : p[0] >= 0xC2 && p[0] < 0xE0 ? 2 : (p[0] & 0xF0) == 0xE0 ? 3 : p[0] >= 0xF0 && p[0] < 0xF5 ? 4 : 0;
    if (n < 2) { *c = p[0]; return n; }
    *c = p[0] & (0x7F >> n);
    for (size_t i = 1; i < n; i++) { if ((p[i] & 0xC0) != 0x80) return 0; *c = *c << 6 | (p[i] & 0x3F); }
    return *c > 0x10FFFF ? 0 : n;
}

// A path as the card has it, in out (NAME_PATH bytes); NULL with errno when it doesn't fit.
const char *name_to_card(const char *path, char *out) {
    size_t at = 0; int run = 0;
    while (*path) {
        uint32_t c; size_t n = utf8(path, &c);
        if (at + 12 > NAME_PATH) { errno = ENAMETOOLONG; return NULL; }
        if (n < 2) { if (run) out[at++] = '}'; run = 0; out[at++] = *path++; continue; } // ASCII, or no UTF-8: as it is
        if (!run) out[at++] = '{';
        run = 1;
        at += c < 0x10000 ? sprintf(out + at, "%04X", c)
            : sprintf(out + at, "%04X%04X", 0xD800 + ((c - 0x10000) >> 10), 0xDC00 + ((c - 0x10000) & 0x3FF));
        path += n;
    }
    if (run) out[at++] = '}';
    out[at] = 0; return out;
}

static int unit(const char *s) {
    int v = 0;
    for (int i = 0; i < 4; i++) {
        char c = s[i]; int d = c >= '0' && c <= '9' ? c - '0' : (c | 32) >= 'a' && (c | 32) <= 'f' ? (c | 32) - 'a' + 10 : -1;
        if (d < 0) return -1;
        v = v << 4 | d;
    }
    return v;
}

// The letters of a run ("{30B8}") into out: the run's length on the card, 0 when it is none of ours.
static size_t run_from_card(const char *s, char *out, size_t cap, size_t *made) {
    size_t i = 1, n = 0;
    while (s[i] != '}') {
        int u = unit(s + i); if (u < 0x80 || (u & 0xFC00) == 0xDC00) return 0;
        uint32_t c = u; i += 4;
        if ((u & 0xFC00) == 0xD800) {
            int low = unit(s + i); if (low < 0 || (low & 0xFC00) != 0xDC00) return 0;
            c = 0x10000 + ((u & 0x3FF) << 10 | (low & 0x3FF)); i += 4;
        }
        if (n + 5 > cap) return 0;
        if (c < 0x800) out[n++] = 0xC0 | c >> 6;
        else if (c < 0x10000) { out[n++] = 0xE0 | c >> 12; out[n++] = 0x80 | (c >> 6 & 0x3F); }
        else { out[n++] = 0xF0 | c >> 18; out[n++] = 0x80 | (c >> 12 & 0x3F); out[n++] = 0x80 | (c >> 6 & 0x3F); }
        out[n++] = 0x80 | (c & 0x3F);
    }
    *made = n; return i == 1 ? 0 : i + 1;
}

// A name off the card as it was given, in out (cap bytes; never longer than it is on the card).
void name_from_card(const char *name, char *out, size_t cap) {
    size_t at = 0, made, n;
    while (*name && at + 1 < cap)
        if (*name == '{' && (n = run_from_card(name, out + at, cap - at, &made))) { at += made; name += n; }
        else out[at++] = *name++;
    out[at] = 0;
}

#ifndef NAMES_TEST
#include <sys/iosupport.h>

static const devoptab_t *g_sd; // libnx's own

#define CARD(p) char p##_b[NAME_PATH]; if (!(p = name_to_card(p, p##_b))) { r->_errno = ENAMETOOLONG; return -1; }
static int nm_open(struct _reent *r, void *f, const char *p, int fl, int m) { CARD(p) return g_sd->open_r(r, f, p, fl, m); }
static int nm_stat(struct _reent *r, const char *p, struct stat *s) { CARD(p) return g_sd->stat_r(r, p, s); }
static int nm_lstat(struct _reent *r, const char *p, struct stat *s) { CARD(p) return g_sd->lstat_r(r, p, s); }
static int nm_unlink(struct _reent *r, const char *p) { CARD(p) return g_sd->unlink_r(r, p); }
static int nm_chdir(struct _reent *r, const char *p) { CARD(p) return g_sd->chdir_r(r, p); }
static int nm_mkdir(struct _reent *r, const char *p, int m) { CARD(p) return g_sd->mkdir_r(r, p, m); }
static int nm_rmdir(struct _reent *r, const char *p) { CARD(p) return g_sd->rmdir_r(r, p); }
static int nm_rename(struct _reent *r, const char *a, const char *b) { CARD(a) CARD(b) return g_sd->rename_r(r, a, b); }
static int nm_utimes(struct _reent *r, const char *p, const struct timeval t[2]) { CARD(p) return g_sd->utimes_r(r, p, t); }
static DIR_ITER *nm_diropen(struct _reent *r, DIR_ITER *d, const char *p) {
    char b[NAME_PATH]; if (!(p = name_to_card(p, b))) { r->_errno = ENAMETOOLONG; return NULL; }
    return g_sd->diropen_r(r, d, p);
}
static int nm_dirnext(struct _reent *r, DIR_ITER *d, char *name, struct stat *s) {
    int n = g_sd->dirnext_r(r, d, name, s);
    if (n == 0) { char b[NAME_PATH]; name_from_card(name, b, sizeof b); strcpy(name, b); }
    return n;
}

// Before the first file with such a name: main.c, first thing.
void names_init(void) {
    static devoptab_t sd;
    int i = FindDevice("sdmc:"); if (i < 0 || g_sd) return;
    g_sd = devoptab_list[i]; sd = *g_sd;
#define OURS(op, f) if (sd.op) sd.op = f
    OURS(open_r, nm_open); OURS(stat_r, nm_stat); OURS(lstat_r, nm_lstat); OURS(unlink_r, nm_unlink); OURS(chdir_r, nm_chdir);
    OURS(mkdir_r, nm_mkdir); OURS(rmdir_r, nm_rmdir); OURS(rename_r, nm_rename); OURS(utimes_r, nm_utimes);
    OURS(diropen_r, nm_diropen); OURS(dirnext_r, nm_dirnext);
    devoptab_list[i] = &sd;
}
#else
#include <assert.h>
static void both(const char *name, const char *card) {
    char a[NAME_PATH], b[NAME_PATH];
    assert(name_to_card(name, a) && !strcmp(a, card)); name_from_card(card, b, sizeof b); assert(!strcmp(b, name));
}
int main(void) {
    both("sdmc:/a b/t.tja", "sdmc:/a b/t.tja");
    both("ジップ/é 1.ogg", "{30B830C330D7}/{00E9} 1.ogg");
    both("🥁x", "{D83EDD41}x");
    both("{}", "{}"); both("{0041}", "{0041}"); both("{30B8", "{30B8"); both("{D83E}", "{D83E}"); both("{beta}{30G8}", "{beta}{30G8}");
    char out[NAME_PATH], back[NAME_PATH], longest[NAME_PATH + 8];
    assert(name_to_card("bad\xE3\x83", out) && !strcmp(out, "bad\xE3\x83"));
    name_from_card("{30b8}", back, sizeof back); assert(!strcmp(back, "ジ")); // FAT keeps the case, a tool may not
    memset(longest, 'a', sizeof longest); longest[sizeof longest - 1] = 0; assert(!name_to_card(longest, out) && errno == ENAMETOOLONG);
    puts("ok"); return 0;
}
#endif
