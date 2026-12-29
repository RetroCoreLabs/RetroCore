#!/bin/bash
# Network card on Linux for a Sun in RetroCore: this computer and the Sun reach each other directly.
#
#   sun-network-linux.sh up     [--card NAME] [--host ADDRESS/BITS] [--sun ADDRESS] [--out]
#   sun-network-linux.sh down   [--card NAME]
#   sun-network-linux.sh status [--card NAME]
#
#   --card NAME           name of the card, up to 15 characters        (rc0)
#   --host ADDRESS/BITS   address of this computer on the card          (192.168.210.1/24)
#   --sun ADDRESS         address the Sun will use; only for the text   (.2 in the same network)
#   --out                 let the Sun out to the LAN and the internet through this computer
#
# "up" can be run twice: it adds only what is missing. "down" takes away only what "up" added.
# Everything is gone after a restart of the computer; run "up" again then.
#
# How "down" knows what is its own, without a file: the card carries the alias "sun-network", and each
# firewall rule the comment "sun-network:NAME". The comment ends in ":fwd" when "up" also had to turn on
# the forwarding of packets.
set -eu

MARK=sun-network
CARD=rc0
HOST=192.168.210.1/24
SUN=
OUT=no

say()   { printf '%s\n' "$*"; }
fail()  { printf 'sun-network-linux.sh: %s\n' "$*" >&2; exit 1; }
usage() { sed -n '2,15s/^# \{0,1\}//p' "$0"; }

# as_root TEXT COMMAND...: says what comes, then does it with sudo.
as_root() {
    say "sudo: $1"
    shift
    if [ "$(id -u)" -eq 0 ]; then "$@"; else sudo "$@"; fi
}

quiet_root() { if [ "$(id -u)" -eq 0 ]; then "$@"; else sudo "$@"; fi; }

card_exists()  { ip link show dev "$CARD" >/dev/null 2>&1; }
card_is_ours() { ip link show dev "$CARD" 2>/dev/null | grep -q "^ *alias $MARK\$"; }
card_is_up()   { ip link show dev "$CARD" | grep -q '[<,]UP[,>]'; }
card_has_host() { ip -4 addr show dev "$CARD" | grep -qF "inet $HOST "; }
forwarding()   { cat /proc/sys/net/ipv4/ip_forward; }

# our_rules TABLE CHAIN [ANY]: the rules this script added for the card (ANY: for any card).
our_rules() {
    local card=${3:-$CARD}
    [ "$card" = ANY ] && card='[^":]*'
    quiet_root iptables -t "$1" -S "$2" | tr -d '"' | grep -E -- "--comment $MARK:$card(:fwd)? " || true
}

# add_rule WHAT TABLE CHAIN MATCH...: puts one rule first in the chain, unless it is there. First, because
# other programs (Docker) set the chain FORWARD to drop what no rule lets through.
add_rule() {
    local what=$1 table=$2 chain=$3
    shift 3
    if printf '%s\n' "$RULES" | grep -qF -- "-A $chain $1 "; then
        say "      there already: $what"
        return
    fi
    shift
    as_root "$what" iptables -t "$table" -I "$chain" "$@"
}

up() {
    if ! card_exists; then
        as_root "make the card $CARD for the user $OWNER" ip tuntap add dev "$CARD" mode tap user "$OWNER"
        as_root "mark the card as made by this script" ip link set dev "$CARD" alias "$MARK"
    elif ! card_is_ours; then
        card_has_host && card_is_up || fail "the card $CARD exists and was not made by this script; give another name with --card"
        say "      $CARD was not made by this script; it stays as it is"
    fi
    card_has_host || as_root "give this computer the address $HOST on $CARD" ip addr add "$HOST" dev "$CARD"
    card_is_up || as_root "switch $CARD on" ip link set dev "$CARD" up

    if [ "$OUT" = yes ]; then
        command -v iptables >/dev/null || fail "--out needs the program iptables"
        local tag="$MARK:$CARD"
        if [ "$(forwarding)" != 1 ]; then
            as_root "let this computer pass packets on (net.ipv4.ip_forward=1)" sysctl -q -w net.ipv4.ip_forward=1
            tag="$tag:fwd"
        fi
        say "sudo: look for the firewall rules of $CARD"
        RULES="$(our_rules filter FORWARD; our_rules nat POSTROUTING)"
        add_rule "let packets from the Sun out" filter FORWARD "-i $CARD" \
            -i "$CARD" -m comment --comment "$tag" -j ACCEPT
        add_rule "let the answers in to the Sun" filter FORWARD "-o $CARD" \
            -o "$CARD" -m conntrack --ctstate ESTABLISHED,RELATED -m comment --comment "$tag" -j ACCEPT
        add_rule "send the Sun's packets out under this computer's address" nat POSTROUTING "-s $NET" \
            -s "$NET" ! -o "$CARD" -m comment --comment "$tag" -j MASQUERADE
    fi

    say ""
    say "In RetroCore, before the Sun starts:   net.link tap:$CARD"
    say "In the Sun, as root (le0 is the card of the Sun-3 and the SPARCstations):"
    say "    ifconfig le0 $SUN netmask $MASK up"
    [ "$OUT" = no ] || say "    route add default ${HOST%/*} 1"
    say "Then from this computer:   ping $SUN"
}

# delete_rules TABLE CHAIN
delete_rules() {
    local line
    our_rules "$1" "$2" | while read -r line; do
        # The line is "-A CHAIN ...", as iptables itself lists it; no word in it holds a space.
        # shellcheck disable=SC2086
        as_root "take away the rule ${line#-A }" iptables -t "$1" -D ${line#-A } </dev/null
    done
}

down() {
    if command -v iptables >/dev/null; then
        say "sudo: look for the firewall rules of $CARD"
        RULES="$(our_rules filter FORWARD; our_rules nat POSTROUTING)"
        delete_rules filter FORWARD
        delete_rules nat POSTROUTING
        if printf '%s\n' "$RULES" | grep -q -- "$MARK:$CARD:fwd "; then
            if [ -n "$(our_rules filter FORWARD ANY)" ]; then
                say "      net.ipv4.ip_forward stays 1: another card of this script needs it"
            else
                as_root "stop passing packets on (net.ipv4.ip_forward=0, as before)" sysctl -q -w net.ipv4.ip_forward=0
            fi
        fi
    fi
    if card_is_ours; then
        as_root "remove the card $CARD" ip link del dev "$CARD"
    elif card_exists; then
        say "      $CARD was not made by this script; it stays"
    else
        say "      there is no card $CARD"
    fi
}

status() {
    if card_exists; then
        ip -br addr show dev "$CARD"
        if card_is_ours; then say "made by this script"; else say "not made by this script"; fi
        if ip link show dev "$CARD" | grep -q NO-CARRIER; then say "no program uses it now"; fi
    else
        say "there is no card $CARD"
    fi
    say "net.ipv4.ip_forward = $(forwarding)"
    if command -v iptables >/dev/null; then
        say "sudo: read the firewall rules of $CARD"
        our_rules filter FORWARD
        our_rules nat POSTROUTING
    fi
}

COMMAND=${1:-}
[ $# -eq 0 ] || shift
while [ $# -gt 0 ]; do
    case $1 in
        --card|--host|--sun) [ $# -ge 2 ] || fail "$1 needs a value" ;;
    esac
    case $1 in
        --card) CARD=$2; shift 2 ;;
        --host) HOST=$2; shift 2 ;;
        --sun)  SUN=$2; shift 2 ;;
        --out)  OUT=yes; shift ;;
        *)      fail "unknown option $1" ;;
    esac
done

[[ $CARD =~ ^[A-Za-z0-9_-]{1,15}$ ]] || fail "the card name may hold letters, digits, - and _, 15 at most"
[[ $HOST =~ ^([0-9]+)\.([0-9]+)\.([0-9]+)\.([0-9]+)/([0-9]+)$ ]] || fail "--host needs an address like 192.168.210.1/24"
BITS=${BASH_REMATCH[5]}
for part in "${BASH_REMATCH[@]:1:4}"; do [ "$part" -le 255 ] || fail "$HOST is not an address"; done
[ "$BITS" -ge 8 ] && [ "$BITS" -le 30 ] || fail "the number after / must be 8 to 30"
number=$(( BASH_REMATCH[1] << 24 | BASH_REMATCH[2] << 16 | BASH_REMATCH[3] << 8 | BASH_REMATCH[4] ))
mask=$(( 0xFFFFFFFF << (32 - BITS) & 0xFFFFFFFF ))
dotted() { printf '%d.%d.%d.%d' $(($1 >> 24 & 255)) $(($1 >> 16 & 255)) $(($1 >> 8 & 255)) $(($1 & 255)); }
NET=$(dotted $((number & mask)))/$BITS
MASK=$(dotted $mask)
SUN=${SUN:-$(dotted $(((number & mask) + 2)))}
OWNER=${SUDO_USER:-$(id -un)}
RULES=

case $COMMAND in
    up)     up ;;
    down)   down ;;
    status) status ;;
    ""|-h|--help|help) usage ;;
    *)      fail "say up, down or status" ;;
esac
