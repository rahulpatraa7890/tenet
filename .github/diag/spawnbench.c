// TEMPORARY diagnostic (fix/macos-hook-start): times process starts, round robin over several variants.
#include <fcntl.h>
#include <signal.h>
#include <spawn.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/resource.h>
#include <sys/wait.h>
#include <time.h>
#include <unistd.h>

#define MAXV 32
#define MAXR 400
#define MARKS 6
extern char **environ;

static uint64_t now(void) {
#ifdef __APPLE__
  return clock_gettime_nsec_np(CLOCK_UPTIME_RAW);
#else
  struct timespec t; clock_gettime(CLOCK_MONOTONIC, &t); return (uint64_t)t.tv_sec * 1000000000ull + t.tv_nsec;
#endif
}
static int cmp(const void *a, const void *b) { double x = *(double *)a, y = *(double *)b; return (x > y) - (x < y); }
static double rank(const double *v, int n, double p) {
  static double s[MAXR]; memcpy(s, v, n * sizeof(double)); qsort(s, n, sizeof(double), cmp);
  int i = (int)(p * n + 0.999999) - 1; if (i < 0) i = 0; if (i >= n) i = n - 1; return s[i];
}
static double wall[MAXV][MAXR], usr[MAXV][MAXR], sys_[MAXV][MAXR], flt[MAXV][MAXR], mk[MAXV][MARKS + 1][MAXR];
static int marked[MAXV];

// usage: spawnbench <rounds> <stdin file> <variants file>; a variant line: name|ENV=val,ENV=val|program arg arg
int main(int argc, char **argv) {
  if (argc < 4) return 2;
  int rounds = atoi(argv[1]), warm = 2, nv = 0;
  static char lines[MAXV][2048]; char *name[MAXV], *envs[MAXV], *cmds[MAXV];
  FILE *f = fopen(argv[3], "r"); if (!f || rounds > MAXR) return 2;
  while (nv < MAXV && fgets(lines[nv], 2048, f)) {
    lines[nv][strcspn(lines[nv], "\n")] = 0; if (!lines[nv][0]) continue;
    char *p = lines[nv]; name[nv] = strsep(&p, "|"); envs[nv] = strsep(&p, "|"); cmds[nv] = p; nv++;
  }
  fclose(f);
  for (int r = -warm; r < rounds; r++) for (int v = 0; v < nv; v++) {
    char eb[2048], cb[2048]; strcpy(eb, envs[v]); strcpy(cb, cmds[v]);
    char *e[512], *a[32]; int ne = 0, na = 0; char *p = eb, *t;
    while ((t = strsep(&p, ","))) if (*t) e[ne++] = t;
    for (char **x = environ; *x && ne < 500; x++) e[ne++] = *x; e[ne] = 0;
    p = cb; while ((t = strsep(&p, " "))) if (*t) a[na++] = t; a[na] = 0;
    int in = open(argv[2], O_RDONLY), ep[2]; if (pipe(ep)) return 2;
    fcntl(ep[0], F_SETFD, FD_CLOEXEC);
    posix_spawn_file_actions_t fa; posix_spawn_file_actions_init(&fa);
    posix_spawn_file_actions_adddup2(&fa, in, 0);
    posix_spawn_file_actions_addopen(&fa, 1, "/dev/null", O_WRONLY, 0);
    posix_spawn_file_actions_adddup2(&fa, ep[1], 2);
    posix_spawn_file_actions_addclose(&fa, ep[1]);
    pid_t pid; struct rusage ru; int st;
    uint64_t t0 = now();
    int rc = posix_spawn(&pid, a[0], &fa, 0, a, e);
    close(ep[1]); close(in);
    if (rc) { printf("%s: spawn failed %d\n", name[v], rc); return 1; }
    char buf[4096]; int n = 0, k; while ((k = read(ep[0], buf + n, sizeof buf - 1 - n)) > 0) n += k; buf[n] = 0; close(ep[0]);
    wait4(pid, &st, 0, &ru); uint64_t t1 = now();
    posix_spawn_file_actions_destroy(&fa);
    if (r < 0) { if (r == -warm) printf("first  %-28s %7.1f ms exit %d\n", name[v], (t1 - t0) / 1e6, WEXITSTATUS(st)); continue; }
    wall[v][r] = (t1 - t0) / 1e6;
    usr[v][r] = ru.ru_utime.tv_sec * 1e3 + ru.ru_utime.tv_usec / 1e3;
    sys_[v][r] = ru.ru_stime.tv_sec * 1e3 + ru.ru_stime.tv_usec / 1e3;
    flt[v][r] = ru.ru_minflt + ru.ru_majflt;
    char *m = strstr(buf, "MARKS ");
    if (m) {
      marked[v] = 1; m += 6; uint64_t prev = t0;
      for (int i = 0; i < MARKS; i++) { uint64_t x = strtoull(m, &m, 10); mk[v][i][r] = ((double)x - (double)prev) / 1e6; prev = x; }
      mk[v][MARKS][r] = ((double)t1 - (double)prev) / 1e6;
    }
  }
  printf("%-28s %7s %7s %7s %7s | %7s %7s %7s\n", "variant", "min", "median", "p95", "max", "user", "sys", "faults");
  for (int v = 0; v < nv; v++) {
    printf("%-28s %7.1f %7.1f %7.1f %7.1f | %7.1f %7.1f %7.0f\n", name[v], rank(wall[v], rounds, 0), rank(wall[v], rounds, .5),
      rank(wall[v], rounds, .95), rank(wall[v], rounds, 1), rank(usr[v], rounds, .5), rank(sys_[v], rounds, .5), rank(flt[v], rounds, .5));
    if (marked[v]) {
      static const char *mn[] = {"spawn->Main", "->pool task", "->request read", "->before write", "->after write", "->before return", "->reaped"};
      for (int i = 0; i <= MARKS; i++) printf("    %-24s median %6.2f p95 %6.2f\n", mn[i], rank(mk[v][i], rounds, .5), rank(mk[v][i], rounds, .95));
    }
  }
  return 0;
}
