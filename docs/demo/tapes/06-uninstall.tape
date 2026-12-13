# Scene 9: clean exit (docs/demo/STORYBOARD.md). Needs: T1.17 (merged).
# Start state: the demo repository after the other scenes, with Tenet installed and an approved rule.

Output artifacts/demo/06-uninstall.mp4
Source docs/demo/tapes/settings.tape
Require git
Require tenet

Hide
Type 'cd "$TENET_DEMO_REPO" && clear'
Enter
Sleep 500ms
Show

Type "tenet uninstall"
Enter
Sleep 5s

Type "ls .tenet/rules"
Enter
Sleep 3s
