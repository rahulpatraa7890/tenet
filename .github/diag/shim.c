// TEMPORARY diagnostic (fix/macos-hook-start): stands in for tenet. In the hook-start test's empty folder it only reads
// stdin to its end and exits 0; for every other call it becomes the real tenet (SHIM_REAL).
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include <unistd.h>
int main(int argc, char **argv) {
  unsigned long long start = clock_gettime_nsec_np(CLOCK_UPTIME_RAW);
  char cwd[4096], buf[4096]; const char *real = getenv("SHIM_REAL");
  if (real && getcwd(cwd, sizeof cwd) && access(".git", F_OK) == 0) { argv[0] = (char *)real; execv(real, argv); return 99; }
  while (read(0, buf, sizeof buf) > 0) {}
  if (getenv("SHIM_MARKS")) fprintf(stderr, "MARKS %llu %llu\n", start, (unsigned long long)clock_gettime_nsec_np(CLOCK_UPTIME_RAW));
  return 0;
}
