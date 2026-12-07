#!/bin/bash
# 에뮬레이터에서 앱·위젯을 실제로 띄워 화면을 찍음 (자동 점검)
set -x
P=kr.featherx.calendar
APK=$(ls android/app/build/outputs/apk/release/*.apk | head -1)
OUT=smoke-android
mkdir -p $OUT
adb install -r "$APK"
adb root; sleep 4; adb wait-for-device
for perm in READ_CALENDAR WRITE_CALENDAR POST_NOTIFICATIONS; do adb shell pm grant $P android.permission.$perm || true; done
adb shell settings put system screen_off_timeout 1800000
adb shell input keyevent 82
# 느린 에뮬레이터의 '응답 없음' 창이 화면을 가리지 않게
adb shell settings put global hide_error_dialogs 1 || true
sleep 20
adb logcat -c
shot() { sleep "${2:-4}"; adb shell am broadcast -a android.intent.action.CLOSE_SYSTEM_DIALOGS >/dev/null 2>&1; sleep 1; adb exec-out screencap -p > "$OUT/$1.png"; }
adb shell am start -W -n $P/.ui.PreviewActivity --ez seed true --es theme light --ez privacy false; shot 1-widgets-light 6
adb shell am force-stop $P
adb shell am start -W -n $P/.ui.PreviewActivity --es theme dark; shot 2-widgets-dark
adb shell am force-stop $P
adb shell am start -W -n $P/.ui.PreviewActivity --es theme light --ez privacy true; shot 3-widgets-privacy
adb shell am force-stop $P
adb shell am start -W -n $P/.ui.PreviewActivity --ez privacy false; sleep 2
adb shell am force-stop $P
adb shell am start -W -n $P/.ui.MainActivity; shot 4-main 6
adb shell input swipe 500 1500 500 600 400; shot 4b-main-scrolled 2
adb shell am start -W -n $P/.ui.MainActivity --es screen settings; shot 5-settings
adb shell am start -W -n $P/.ui.MainActivity --es screen history; shot 5b-history
adb shell am start -W -n $P/.ui.DayActivity --es date "$(date +%F)"; shot 6-day
adb shell am force-stop $P
adb shell am start -W -n $P/.ui.QuickAddActivity -a android.intent.action.SEND -t text/plain --es android.intent.extra.TEXT "'다음주 화요일 오후 3시 투자심의위원회 #업무'"; shot 7-quickadd
adb shell input keyevent 4; sleep 1
adb shell am force-stop $P
adb shell am start -W -n $P/.ui.EditActivity --es type event --es date "$(date +%F)" --es time 10:15 --es title "'새 회의'"; shot 8-edit-event
adb shell am force-stop $P
adb shell am start -W -n $P/.ui.EditActivity --es type todo --es date "$(date +%F)" --es title "'보고서 정리'"; shot 9-edit-todo
adb logcat -d > $OUT/logcat.txt
grep -E "FATAL|AndroidRuntime|FeatherPreview|E/.*kr.featherx" $OUT/logcat.txt > $OUT/crash.txt || true
echo "=== 오류 기록 ==="; cat $OUT/crash.txt | head -60
exit 0
