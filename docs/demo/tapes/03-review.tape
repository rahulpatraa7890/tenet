# Scene 5: approve (docs/demo/STORYBOARD.md). Needs: T3.9 (tenet review). Do not record before.
# Start state: the candidate stored by tapes/02-learn.tape.
# SPEC.md section 7.7 names the choices (approve, edit, reject) but not the keys or prompt text of
# `tenet review`. Once T3.9 is merged, add here the keys that choose "approve" for the candidate, from the real
# prompt, and the keys that leave review. If the generated rule id is not the one the storyboard uses, keep it:
# scenes 6 and 8 use the real id.

Output artifacts/demo/03-review.mp4
Source docs/demo/tapes/settings.tape
Require tenet

Hide
Type 'cd "$TENET_DEMO_REPO" && clear'
Enter
Sleep 500ms
Show

Type "tenet review"
Enter
Sleep 8s
