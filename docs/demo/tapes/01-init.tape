# Scene 2: set up (docs/demo/STORYBOARD.md). Needs: T1.15, T1.16 (merged).
# Start state: the demo repository with its commits and no .tenet/ folder.

Output artifacts/demo/01-init.mp4
Source docs/demo/tapes/settings.tape
Require git
Require tenet

Hide
Type 'cd "$TENET_DEMO_REPO" && clear'
Enter
Sleep 500ms
Show

Type "git log --oneline -3"
Enter
Sleep 2s

Type "tenet init"
Enter
Sleep 5s

Type "tenet doctor"
Enter
Sleep 6s
