# Shared settings for every Tenet demo tape (PLAN T6.9). Each tape includes this file with `Source`.
# Run every tape from the root of the Tenet repository, with these set in the environment first:
#   TENET_DEMO_REPO  absolute path of the fictional demo repository (docs/demo/assets/README.md)
#   PATH             includes the folder of the `tenet` build being recorded (ast-grep beside it)
# Recordings are written to artifacts/demo/, which git ignores. Never commit a recording.
# No tape types, prints or opens an API key or the user config file.

Set Shell "bash"
Set FontSize 22
Set Width 1920
Set Height 1080
Set Padding 40
Set Framerate 30
Set TypingSpeed 50ms
Set Theme "Dracula"
