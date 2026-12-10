#!/bin/bash
# 깜빡이 TS 판 Mac 설치 (Apple Silicon)
# Windows 에서 만든 앱을 이 Mac 에서 실행할 수 있게 준비하고 응용 프로그램 폴더에 넣는다.
# 새 버전을 받았을 때도 이 파일을 다시 실행하면 같은 자리에 덮어쓴다 (패치).
# 사용: 터미널에서  bash 설치.sh   (이 파일과 '깜빡이 TS.app' 이 같은 폴더에 있어야 함)
set -e
cd "$(dirname "$0")"
APP="깜빡이 TS.app"
if [ ! -d "$APP" ]; then
  echo "'$APP' 을 찾지 못했어요. 설치.sh 와 같은 폴더에 두세요."
  exit 1
fi

echo "1/4 실행 권한 확인"
chmod +x "$APP/Contents/MacOS/Electron"

echo "2/4 인터넷·다른 PC 에서 온 파일 표시(격리) 지우기"
xattr -cr "$APP"

echo "3/4 이 Mac 전용 서명 (Apple Silicon 은 서명 없는 앱을 실행하지 않음)"
find "$APP/Contents/Resources/app" -name "*.node" -exec codesign --force --sign - {} \;
codesign --force --deep --sign - "$APP"

echo "4/4 응용 프로그램 폴더에 넣기"
osascript -e 'quit app "깜빡이 TS"' >/dev/null 2>&1 || true
sleep 1
if rm -rf "/Applications/$APP" 2>/dev/null && cp -R "$APP" /Applications/ 2>/dev/null; then
  echo "완료: 응용 프로그램 폴더의 깜빡이 TS 를 엽니다."
  open "/Applications/$APP"
else
  echo "응용 프로그램 폴더에 넣지 못했어요 (권한). 이 폴더의 앱을 바로 엽니다."
  open "$APP"
fi
