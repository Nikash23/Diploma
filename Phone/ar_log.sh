#!/bin/bash
# Журнал AR с телефона. Телефон подключён кабелем, отладка по USB включена.
#   bash Phone/ar_log.sh start  - перед проверкой: очистить журнал на телефоне
#   bash Phone/ar_log.sh save   - после проверки: сохранить в Phone/Logs/phone.txt
# Берутся только строки нашего приложения и ARCore, остальное с телефона не сохраняется.
ADB=$(ls -d "/c/Program Files/Unity/Hub/Editor/"*"/Editor/Data/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb.exe" 2>/dev/null | tail -1)
OUT="$(cd "$(dirname "$0")" && pwd)/Logs/phone.txt"
if [ -z "$ADB" ]; then echo "Не нашла adb.exe в папке Unity"; exit 1; fi
if ! "$ADB" get-state >/dev/null 2>&1; then echo "Телефон не виден. Вставь кабель, разблокируй телефон и разреши отладку, потом повтори команду."; exit 1; fi
case "$1" in
  start) "$ADB" logcat -G 16M; "$ADB" logcat -c; echo "Готово. Отключай кабель и проверяй приложение." ;;
  save)  mkdir -p "$(dirname "$OUT")"
         "$ADB" logcat -d -v time | grep -aiE "\[AR\]|Unity|arcore|com\.google\.ar|motion_tracking|vio|sixseven" > "$OUT"
         echo "Сохранено строк: $(wc -l < "$OUT"), из них наших: $(grep -ac '\[AR\]' "$OUT")" ;;
  *) echo "Напиши: bash Phone/ar_log.sh start   или   bash Phone/ar_log.sh save" ;;
esac
