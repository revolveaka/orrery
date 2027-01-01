// TEST ONLY: stand-ins for an old, a good, a crashing and a hanging version of the program.
#include <windows.h>
#include <stdio.h>
#include <string.h>
int main(int c, char **v) { char p[MAX_PATH]; GetModuleFileNameA(0, p, MAX_PATH); strcat(p, ".log"); FILE *f = fopen(p, "a"); fprintf(f, KIND); for (int i = 1; i < c; i++) fprintf(f, " %s", v[i]); fprintf(f, "\n"); fclose(f);
#ifdef CRASH
  return 3;
#endif
#ifndef HANG
  if (c > 2 && !strcmp(v[1], "--updated")) { char n[200] = "Local\\Orrery.Updated."; strcat(n, v[2]); HANDLE h = OpenEventA(EVENT_MODIFY_STATE, 0, n); if (h) SetEvent(h); }
  return 0;
#endif
  Sleep(60000); return 0; }
