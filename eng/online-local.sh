#!/bin/bash
# Two games on this machine playing online with each other: no server, no account (WADDAMBURO_ONLINE_LOCAL=1).
# Each gets a scratch game folder (the game's data and custom songs linked in), Waddamburo's frontend, and a name
# (Host, Guest). In the first window pick Online, then Host a room (or Quick play); in the second, Online, then Join
# (or Quick play: it joins the room that is open). The second window is muted. Logs go to <out>/host.log, guest.log.
# Extra arguments go to both games, e.g. --skin-dev="$PWD/skins/starter".
#
# --homes only makes the two scratch folders (<out>/home/Host and Guest) and stops: VS Code's "Online local" launch
# runs both games under the debugger itself.
#
# usage: eng/online-local.sh [--homes] <game-root> [out, default /tmp/waddamburo-online] [game args...]
set -u
homes_only=0
[ "${1:-}" = --homes ] && { homes_only=1; shift; }
root=$(realpath "$1"); shift
out=$(realpath -m "${1:-/tmp/waddamburo-online}"); [ $# -gt 0 ] && shift
cd "$(dirname "$0")/.."

home() { # name volume -> the folder
    local home="$out/home/$1"
    mkdir -p "$home/waddamburo"
    for linked in data custom_songs cache; do
        [ -e "$root/$linked" ] && ln -sfn "$root/$linked" "$home/$linked"
    done
    printf 'mode = home\nfrontend = waddamburo\ndev_no_focus_pause = true\nmaster_volume = %s\n' "$2" > "$home/waddamburo/config.cfg"
    echo "$home"
}

play() { # name volume args...
    local name=$1 volume=$2; shift 2
    WADDAMBURO_ONLINE_LOCAL=1 WADDAMBURO_NAME=$name \
        dotnet run --no-build --project src/Waddamburo.App -- "$(home "$name" "$volume")" "$@" > "$out/${name,,}.log" 2>&1 &
}

if [ $homes_only = 1 ]; then
    home Host 100 >/dev/null
    home Guest 0 >/dev/null
    exit 0
fi
dotnet build src/Waddamburo.App >/dev/null || exit 1
play Host 100 "$@"
sleep 2
play Guest 0 "$@"
echo "Two games running; logs in $out. Close both windows to end."
wait
