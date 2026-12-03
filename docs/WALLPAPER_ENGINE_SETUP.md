# Wallpaper Engine 적용 가이드

Desktop Calendar Glass는 Wallpaper Engine의 **Web Wallpaper(Chromium Embedded Framework)** 환경에 맞춰 제작되었습니다.

---

## 방법 A: 로컬 Web Wallpaper로 등록 (권장)
백엔드가 아직 부팅 중이거나 잠시 꺼져 있어도 배경화면 프레임과 브라우저 캐시·더미 모드가 즉시 표시됩니다.

1. **Wallpaper Engine**을 실행합니다.
2. 좌측 하단의 **배경화면 열기(Open Wallpaper)** → **배경화면 만들기 / 파일에서 열기**를 클릭합니다.
3. 프로젝트의 다음 파일을 선택합니다:
   ```text
   <프로젝트 루트>\wallpaper\index.html
   ```
   *(같은 폴더의 `wallpaper\project.json`이 자동으로 인식되어 사용자 설정 속성이 함께 로드됩니다.)*
4. 우측 패널에서 원하는 옵션을 조정합니다:
   - **하단 여백 - 작업표시줄 회피**: `2 ~ 12vh` (기본 `6vh`)
   - **주 시작 요일**: 일요일 시작 / 월요일 시작
   - **시계 초 표시**: 켜기 / 끄기
   - **데모 일정 강제 사용**: Google 연동 전 테스트용 더미 일정 표시
   - **로컬 백엔드 포트**: 기본 `18420` (`.env`에서 포트를 바꾼 경우 동일하게 변경)
   - **배경 · Liquid Glass 설정 단일 저장소 규칙**:
     - 기본값(`Wallpaper Engine 외관 덮어쓰기 = 끔`)에서는 `/setup` 페이지 및 배경화면 내 **설정(톱니바퀴) 패널**이 공유하는 `data/appearance.json`을 단일 원본으로 사용합니다.
     - `Wallpaper Engine 외관 덮어쓰기`를 **켬**으로 바꾸면 Wallpaper Engine 사이드바의 배경 종류, 이미지 파일, 단색, 배경 블러(`0~30px`), 배경 어둡게(`0~70%`), 배경 밝기(`50~150%`), 유리 패널 불투명도/블러/텍스트 톤이 우선 적용됩니다(기존 `data/appearance.json`은 덮어쓰지 않음).

---

## 방법 B: Open from URL로 실행
로컬 파일 CORS 설정과 무관하게 항상 FastAPI와 동일 출처(`127.0.0.1`)로 실행하고 싶을 때 사용할 수 있습니다.

1. 로컬 백엔드가 실행 중인지 확인합니다(`http://127.0.0.1:18420/api/health`).
2. Wallpaper Engine에서 **배경화면 열기 → URL에서 열기(Open from URL)** 를 선택합니다.
3. 다음 주소를 입력합니다:
   ```text
   http://127.0.0.1:18420/
   ```
*(참고: Open from URL 모드에서는 `project.json` 사용자 속성 슬라이더가 제공되지 않으며, 백엔드 미실행 시 페이지 로드가 지연될 수 있습니다.)*

---

## CEF 환경 제약사항 및 디버깅 팁
- **로컬 서버 통신(`127.0.0.1`)**: 백엔드가 `Access-Control-Allow-Origin: *` 및 `Access-Control-Allow-Private-Network: true` 헤더를 응답하므로 `file://` origin에서도 `fetch` 통신이 가능하도록 설계되어 있습니다.
- **CEF DevTools 디버깅**: 만약 로컬 환경에서 네트워크나 렌더링 상태를 직접 확인하려면:
  1. Wallpaper Engine **설정 → 일반(General)** → **CEF 개발자 도구 포트(CEF devtools port)**에 `8080` 입력
  2. Chrome에서 `http://localhost:8080` 접속 후 실행 중인 배경화면 인스턴스를 클릭해 Console/Network 탭 확인
- **일정 클릭 및 키보드 입력**: Windows 바탕화면 아이콘이 표시된 상태에서는 바탕화면 레이어의 클릭/키 입력이 아이콘에 가릴 수 있습니다. 일정 클릭(+N 팝오버 등)은 빈 영역 또는 Wallpaper Engine 설정의 **바탕화면 아이콘 숨기기/클릭 허용** 상태에 따라 동작합니다.
- **전체화면 일시정지 대응**: 게임이나 전체화면 앱 실행 시 Wallpaper Engine의 `setPaused` 신호를 받아 타이머를 중지하고, 복귀 시 즉시 시계와 일정을 갱신합니다.
