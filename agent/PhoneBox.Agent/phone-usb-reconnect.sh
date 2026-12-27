#!/system/bin/sh
# PhoneBox: finds the computer again when it was switched on with the phone already plugged in (#1825).
#
# A computer that is starting does not answer on its USB port yet. After 5 seconds without an answer Android takes the
# port for a wall charger and stays with that: the phone only charges until the cable is plugged in again. There is no
# adb at that moment, so this runs on the phone. The agent starts it over adb (AdbReverse.UsbReconnect.cs); it keeps
# running while the computer is off and ends when the phone restarts.
#
# It acts only on a port that looked like a computer for a few seconds and then like a charger: a wall charger looks
# like one at once, and a computer that answered for longer was really there. Then it asks for the other role (power
# source and USB host). The computer refuses, the port lets go for about 8 seconds, and Android detects everything
# again, as after a replug. "svc usb resetUsbPort" is not enough: it does not repeat the charger detection.
#
# $1 names this version of the script, so the agent can tell which one is running.
DIR=${PHONEBOX_DIR:-/data/local/tmp}        # the three variables are for the tests
UPTIME=${PHONEBOX_UPTIME:-/proc/uptime}
BOOT=${PHONEBOX_BOOT:-/proc/sys/kernel/random/boot_id} # another one at each start of the phone
SYS=${PHONEBOX_SYS:-/sys/class}          # the kernel's USB-C classes, checked before anything asks Android about USB
SELF=$DIR/phonebox-usb.sh # the agent deletes it to stop this script: gone means stop
LOG=$DIR/phonebox-usb.log
PIDFILE=$DIR/phonebox-usb.pid
HELD=$DIR/phonebox-usb.held # there while this script holds Android's own wake lock (below), with the boot it was taken in
SWAP=$DIR/phonebox-usb.swap # there while the port has the other role from a swap, with the boot: see swap_on below
MAX=15   # replugs for one start of the computer, about 5 minutes
BRIEF=12 # seconds: a port that answered for this long is a computer

trim() { if [ -f "$LOG" ] && [ "$(wc -l < "$LOG")" -gt 300 ]; then tail -n 150 "$LOG" > "$LOG.tmp" && mv "$LOG.tmp" "$LOG"; fi; }
log() { echo "$(date '+%m-%d %H:%M:%S') $*" >> "$LOG"; trim; } # at each line: a port that comes and goes cannot grow it
seconds() { read -r up idle < "$UPTIME"; echo "${up%%.*}"; }
power() {
  case "$(dumpsys battery 2>/dev/null)" in
    *"USB powered: true"*) echo usb ;;
    *"AC powered: true"*) echo ac ;;
    *) echo none ;;
  esac
}
# the first power_role line is the port's own state, the others list what it could be
role() { dumpsys usb 2>/dev/null | sed -n 's/^ *power_role=//p' | head -n 1; }

# A phone that sleeps freezes this script. The processor is kept on while it decides or tries; the screen may go off.
# The PhoneBox app holds the wake lock (UsbWakeReceiver.kt) and answers result=1: it lets go by itself a minute after
# the last ask, so the script asks again every 30 seconds, and a script that was stopped cannot keep the phone awake.
# Android turns an app's lock off while the app sits idle in the background ("DISABLED" in dumpsys power), and an app
# from before that receiver does not answer: then "cmd power set-wakelock", which some Android versions have (Android
# 17 does, older ones may not). That one is shared by every adb shell and stays until it is let go, even past the end
# of a script that was killed outright, so the script notes it in $HELD and only a lock noted there is let go. One that
# another adb shell already holds is used as it is ("shared"): neither noted nor let go, or this would end that one's
# lock. With none the script still works, but a phone that sleeps meanwhile may only find the computer once it wakes.
WAKE="am broadcast -f 32 -a net.oxog.phonebox.deskpanel.USB_RECONNECT_WAKE -n net.oxog.phonebox.deskpanel/.UsbWakeReceiver --ez hold"
want=0  # 1: deciding or trying, the processor should stay on
lock=   # who holds it: app, cmd, shared (another adb shell), none (nobody could), empty (not asked)
asked=0
hold() {
  want=1
  case $lock in
    cmd) return ;;
    app | shared | none) if [ $(($(seconds) - asked)) -lt 30 ]; then return; fi ;;
  esac
  asked=$(seconds)
  answered=0
  case "$($WAKE true 2>/dev/null)" in *"result=1"*) answered=1 ;; esac
  if [ $answered = 1 ] && ! dumpsys power 2>/dev/null | grep -q "'PhoneBox:usb-reconnect'.* DISABLED"; then lock=app; return; fi
  # Android keeps one such lock for all adb shells, the one "acquire" below takes (display -1, no -d), and "list" says
  # whether it is held. Asked again every 30 seconds while shared: the other shell may let go of it meanwhile.
  if cmd power set-wakelock list 2>/dev/null | grep -q '^Display -1, wakelock type: PARTIAL_WAKE_LOCK: WakeLock{[0-9a-f]* held=true'; then
    if [ $answered = 1 ]; then $WAKE false >/dev/null 2>&1; fi
    lock=shared
    return
  fi
  case "$(cmd power set-wakelock acquire PARTIAL_WAKE_LOCK 2>/dev/null)" in
    *"held=true"*)
      cat "$BOOT" > "$HELD" 2>/dev/null || : > "$HELD"
      if [ $answered = 1 ]; then $WAKE false >/dev/null 2>&1; fi
      lock=cmd
      return
      ;;
  esac
  if [ $answered = 1 ]; then lock=app; return; fi # turned off for now; asked again in 30 seconds, it may be on again
  if [ "$lock" != none ]; then log "no wake lock: neither the app nor Android keeps the phone awake"; fi
  lock=none
}
release() {
  case $lock in
    app) $WAKE false >/dev/null 2>&1 ;;
    cmd) cmd power set-wakelock release PARTIAL_WAKE_LOCK >/dev/null 2>&1; rm -f "$HELD" ;;
  esac
  want=0
  lock=
}
# A script killed outright, or a phone that restarted, leaves $HELD behind: only a lock taken in this boot is still held.
forget() {
  if [ -f "$HELD" ] && [ "x$(cat "$HELD")" = "x$(cat "$BOOT" 2>/dev/null)" ]; then
    cmd power set-wakelock release PARTIAL_WAKE_LOCK >/dev/null 2>&1
  fi
  rm -f "$HELD"
}

swapped=0 # 1: this script asked the port for the other role and has not seen it come back yet
# $SWAP outlives the script that swapped: a newer script that replaces it, or the agent that stops it, asks the role back
# when Android still kept it at the end, or the phone would power the computer until the cable is pulled. Only one from
# this boot counts: a restart of the phone gives the port its own role again.
swap_on() { swapped=1; cat "$BOOT" > "$SWAP" 2>/dev/null || : > "$SWAP"; }
swap_off() { swapped=0; asks=0; rm -f "$SWAP"; }
asks=0    # times it asked for it back
# A laptop can take the role: the phone then powers it and runs its battery down. Android may refuse to give it back,
# so it is asked for again each round, with the processor kept on, until the port has it. True while it is away. A
# phone that powers a USB stick of its own is left alone: this script did not ask for that role.
away() {
  if [ $swapped = 0 ]; then return 1; fi
  if [ "$(role)" != source ]; then
    if [ $asks -gt 1 ]; then log "the port has its role back after $asks asks"; fi
    swap_off
    return 1
  fi
  hold
  dumpsys usb set-port-roles "$port" sink device >/dev/null 2>&1
  asks=$((asks + 1))
  if [ $asks = 2 ]; then log "Android kept the other role: asking for it back until it gives it"; fi
  return 0
}
# Stopped (the agent, or a newer script): the port gets its role back, asked for a few seconds, and the lock goes. Still
# refused then: $SWAP stays, for the newer script or the agent to ask again. Deleted by the agent: no log or process id
# stays behind either.
quit() {
  if [ $swapped = 1 ]; then
    dumpsys usb set-port-roles "$port" sink device >/dev/null 2>&1
    n=0
    while [ $n -lt 3 ] && [ "$(role)" = source ]; do
      sleep 1
      dumpsys usb set-port-roles "$port" sink device >/dev/null 2>&1
      n=$((n + 1))
    done
    if [ "$(role)" = source ]; then log "stopped while the port still has the other role"; else swap_off; fi
  fi
  release
  if [ ! -f "$SELF" ]; then rm -f "$PIDFILE" "$LOG"; fi
  exit 0
}

replug() {
  swap_on # before the ask: a script killed right after it still leaves the note
  dumpsys usb set-port-roles "$port" source host >/dev/null 2>&1
  sleep 4
  n=0
  while [ "$(power)" = none ] && [ $n -lt 10 ]; do
    if [ "$(role)" = source ]; then
      log "the other side took the role: giving it back, not trying again"
      tries=$MAX
      return # given back at once by the loop below (away)
    fi
    n=$((n + 1))
    if [ $want = 1 ]; then hold; fi
    sleep 2
  done
  if [ "$(role)" != source ]; then swap_off; fi
  sleep 7 # powered again: without a computer it takes 5 seconds to look like a charger
}

old=$(cat "$PIDFILE" 2>/dev/null)
if [ -n "$old" ] && [ "$old" != $$ ] && grep -q phonebox-usb.sh "/proc/$old/cmdline" 2>/dev/null; then
  kill "$old" 2>/dev/null # it may have just ended by itself
  n=0
  while [ -d "/proc/$old" ] && [ $n -lt 10 ]; do sleep 1; n=$((n + 1)); done # it gives back what it took
fi
forget
echo $$ > "$PIDFILE" # at once: the agent finds a script that is still starting
trap quit TERM INT
# A phone without a USB-C port class (a micro-USB tablet on a custom ROM, #2097) is left alone before "dumpsys usb" is
# asked anything: on such a phone reading or changing the port roles can restart the whole phone, and the agent starts
# this script again at each connection, so it never finishes starting. typec is the kernel's USB-C class; dual_role_usb
# is the older one of Android 9 kernels that came before it.
if [ ! -d "$SYS/typec" ] && [ ! -d "$SYS/dual_role_usb" ]; then log "no USB-C port class (typec or dual_role_usb): nothing to do"; rm -f "$PIDFILE"; exit 0; fi
port=$(dumpsys usb 2>/dev/null | sed -n '/usb_ports=/,$s/^ *id=\([A-Za-z0-9_-]*\)$/\1/p' | head -n 1)
if [ -z "$port" ]; then log "no USB-C port that can change its role"; rm -f "$PIDFILE"; exit 0; fi
log "started on $port, pid $$, version $1"
if [ -f "$SWAP" ]; then # left by the script this one replaced, after the wait above: it has ended
  if [ "x$(cat "$SWAP")" = "x$(cat "$BOOT" 2>/dev/null)" ]; then
    swapped=1 # asked back by away() in the first round
    log "the script before left the port with the other role: asking for it back"
  else
    rm -f "$SWAP"
  fi
fi

last=    # the state of the round before; empty when it says nothing about this one
since=0  # when the port began to look like a computer
taken=0  # 1: it looked like a computer, then like a charger
tries=0
before=$(seconds)
while :; do
  if [ ! -f "$SELF" ]; then quit; fi # deleted: the agent stopped it, even if it could not reach this process
  t=$(seconds)
  # The phone slept in between: what it saw before says nothing about now, as for a computer that started meanwhile.
  # The price: a wake that is not the computer's doing, in the 12 seconds before that computer shuts down, can cost one
  # useless round of replugs (CodeRabbit on #1969); keeping the old state instead would miss the computer that started.
  if [ $((t - before)) -gt 10 ]; then last=; fi
  before=$t
  if away; then sleep 3; continue; fi # nothing else until the port has its role back
  now=$(power)
  if [ "$now" != "$last" ]; then log "power: $now"; fi
  if [ $want = 1 ]; then hold; fi # still deciding or trying: ask again before it lets go
  case $now in
    usb)
      if [ "$last" != usb ]; then since=$t; hold; fi
      if [ $want = 1 ] && [ $((t - since)) -ge $BRIEF ]; then
        if [ $tries -gt 0 ]; then log "computer found after $tries replug(s)"; fi
        tries=0
        taken=0
        release
      fi
      ;;
    ac)
      case $last in
        usb) if [ $((t - since)) -lt $BRIEF ]; then taken=1; fi ;;
        replug | ac) ;;
        *) taken=0 ;;
      esac
      if [ $taken = 0 ]; then
        release
      elif [ $tries -ge $MAX ]; then
        log "no computer answered: waiting for the next plug"
        taken=0
        release
      elif [ "$last" != usb ]; then # seen twice: an unplugged phone says ac for a second too
        tries=$((tries + 1))
        log "replug $tries of $MAX"
        replug
        last=replug
        before=$(seconds)
        continue
      fi
      ;;
    none)
      taken=0
      tries=0
      release
      ;;
  esac
  last=$now
  sleep 3
done
