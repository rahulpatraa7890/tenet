# Second step of the GitHub Action (action.yml, SPEC.md §7.23): unpacks the release archive of TENET_VERSION, once its
# SHA-256 matches the release's SHA256SUMS, or the local archive TENET_ARCHIVE, and writes the path of its executable to
# the step output `tenet`. Every failure stops the job: exit 2 for a wrong input, 3 for anything else. Input text is
# never printed, so it cannot add a workflow command to the log. Runs in macOS's bash 3.2 too.
set -euo pipefail
export LC_ALL=C

fail() {
  echo "::error title=tenet::$2"
  exit "$1"
}

# Exit 1 is the check's own result for a violation, so a command that fails unexpectedly never ends the step with it.
trap 'fail 3 "installing Tenet stopped unexpectedly; see the message above"' ERR

# Git Bash's tar reads the colon of D:\... as a host name, so Windows paths are converted first.
unix_path() {
  if command -v cygpath > /dev/null; then cygpath -u -- "$1"; else printf '%s\n' "$1"; fi
}

runner_rid() {
  local os arch
  case "$RUNNER_ARCH" in
    X64) arch=x64 ;;
    ARM64) arch=arm64 ;;
    *) return 1 ;;
  esac
  case "$RUNNER_OS" in
    Windows) os=win ;;
    macOS) os=osx ;;
    Linux)
      os=linux
      # musl's ldd prints its name on stderr and exits 1.
      case "$(ldd --version 2>&1 || true)" in
        *musl*) os=linux-musl ;;
      esac
      ;;
    *) return 1 ;;
  esac
  echo "$os-$arch"
}

sha256_of() {
  if command -v sha256sum > /dev/null; then sha256sum < "$1"; else shasum -a 256 < "$1"; fi | cut -d ' ' -f 1
}

# Downloads the file $1 of the release into the work folder. The time limits stop a stalled download (T4.11-a5).
download() {
  curl --fail --silent --show-error --location --proto '=https' --proto-redir '=https' \
    --connect-timeout 30 --max-time 300 --retry 3 --retry-max-time 300 \
    --output "$work/$1" "https://github.com/rahulpatraa7890/tenet/releases/download/v$TENET_VERSION/$1" ||
    fail 3 "could not download $1 of Tenet $TENET_VERSION"
}

if [ -n "$TENET_VERSION" ] && [ -n "$TENET_ARCHIVE" ]; then
  fail 2 "set the input version or tenet-path, not both"
fi

extension=.tar.gz
exe=tenet
if [ "$RUNNER_OS" = Windows ]; then
  extension=.zip
  exe=tenet.exe
fi

work=$(mktemp -d "$(unix_path "$RUNNER_TEMP")/tenet-action-XXXXXX")

if [ -n "$TENET_ARCHIVE" ]; then
  archive=$(unix_path "$TENET_ARCHIVE")
  name=$(basename -- "$archive" "$extension")
  if [ ! -f "$archive" ] || ! [[ "$name" =~ ^tenet-[0-9A-Za-z.-]+$ ]]; then
    fail 2 "the input tenet-path is not a tenet-<version>-<rid>$extension file"
  fi
else
  if ! [[ "$TENET_VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$ ]]; then
    fail 2 "set the input version to a Tenet release, for example 0.1.0"
  fi

  rid=$(runner_rid) || fail 3 "there is no Tenet archive for this runner's system"
  name=tenet-$TENET_VERSION-$rid
  archive=$work/$name$extension

  download SHA256SUMS
  expected=$(awk -v file="$name$extension" 'NF == 2 && $2 == file { print $1 }' "$work/SHA256SUMS")
  if ! [[ "$expected" =~ ^[0-9a-f]{64}$ ]]; then
    fail 3 "SHA256SUMS of Tenet $TENET_VERSION does not list $name$extension exactly once"
  fi

  download "$name$extension"
  if [ "$(sha256_of "$archive")" != "$expected" ]; then
    fail 3 "$name$extension does not match its published SHA-256; it was not run"
  fi
fi

if [ "$extension" = .zip ]; then
  # Windows' own tar reads zip archives; Git Bash's does not, and GitHub's runners have no unzip.
  "$SYSTEMROOT/System32/tar.exe" -xf "$(cygpath -w "$archive")" -C "$(cygpath -w "$work")" ||
    fail 3 "could not unpack $name$extension"
else
  tar -xzf "$archive" -C "$work" || fail 3 "could not unpack $name$extension"
fi

tenet=$work/$name/$exe
if [ ! -f "$tenet" ] || [ ! -x "$tenet" ]; then
  fail 3 "$name$extension holds no $name/$exe that can run"
fi

echo "tenet=$tenet" >> "$GITHUB_OUTPUT"
