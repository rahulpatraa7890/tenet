# Scene 4: learn (docs/demo/STORYBOARD.md). Needs: T3.7 (full chain to stored candidates). Do not record before.
# Start state: three silent corrections from three separate Claude Code sessions are recorded (scene 3 and the
# two off-camera sessions); the repo config has learning.auto: false; the user config names an LLM provider and
# its key is in the environment. This is the only tape that makes network calls: the LLM provider's, made by
# `tenet learn` itself.

Output artifacts/demo/02-learn.mp4
Source docs/demo/tapes/settings.tape
Require tenet

Hide
Type 'cd "$TENET_DEMO_REPO" && clear'
Enter
Sleep 500ms
Show

Type "tenet learn"
Enter
# The run time depends on the provider. Lengthen this sleep if the usage line is not on screen at the end;
# cut the waiting time in the edit, never the output.
Sleep 60s
