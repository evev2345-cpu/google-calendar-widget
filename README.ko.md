<p align="center">
  <img src="docs/icon-120.png" width="96" height="96" alt="Desktop Calendar Glass Logo" />
</p>

<h1 align="center">Desktop Calendar Glass</h1>

<p align="center">
  Windows 바탕화면 위에 투명한 유리 질감으로 띄우는 <strong>월간 Google Calendar 데스크톱 위젯</strong>
</p>

<p align="center">
  <a href="README.md">English</a> | <strong>한국어</strong>
</p>

<p align="center">
  <a href="https://evev2345-cpu.github.io/google-calendar-widget/">홈페이지</a> ·
  <a href="https://evev2345-cpu.github.io/google-calendar-widget/privacy.html">개인정보처리방침</a> ·
  <a href="https://evev2345-cpu.github.io/google-calendar-widget/terms.html">이용약관</a> ·
  <a href="docs/GOOGLE_OAUTH_SETUP.md">OAuth 설정 가이드</a>
</p>

---

## 미리보기

| 풀사이즈 달력 | 작은 위젯 | 설정 패널 |
| :---: | :---: | :---: |
| ![풀사이즈](docs/assets/preview-full.png) | ![작은 위젯](docs/assets/preview-compact.png) | ![설정 패널](docs/assets/preview-settings.png) |

---

## 주요 기능

- **투명 데스크톱 위젯 (Windows 11 Clear Glass)**
  - 기존 Wallpaper Engine(움직이는 영상/씬)이나 바탕화면 배경을 그대로 유지한 채, 투명한 유리 패널 달력만 바탕화면 바닥에 고정해 띄웁니다 (`pywebview` + `pystray` + Win32).
  - 설정 패널에서 **유리 불투명도**, **유리 광택·반사 강도**, **어두운/밝은 텍스트 톤**, **창 이동·크기 조절 잠금/해제**, **중앙 80% 위치 복원**을 실시간으로 조절할 수 있습니다.
- **다중 Google 계정 통합 동기화**
  - 개인·학교·회사 등 여러 Google 계정을 연결해 선택한 캘린더의 일정을 한 달력에 통합 표시합니다.
  - 5분 주기 자동 동기화 및 수동 동기화, 긴 일정 제목 자동 줄바꿈, 날짜 클릭 시 상세 팝오버, 셀 높이 초과 시 동적 `+N` 요약을 지원합니다.
- **독립 텍스트 크기 조절 (CSS 변수 기반, `zoom` 미사용)**
  - **전체 UI 글자 크기 (`75% ~ 150%`)** 와 **일정 제목·시간 글자 크기 (`75% ~ 150%`)** 를 각각 독립적으로 조절할 수 있습니다.
  - 위젯 창 크기 조절과 텍스트 크기가 서로 독립적으로 동작하며, 원할 경우 **위젯 크기에 맞춰 자동 조절** 옵션도 켤 수 있습니다.
- **한국어 / 영어 다국어 지원 (i18n)**
  - 설정 패널과 `/setup` 화면에서 **자동(시스템 언어) / 한국어 / English**를 페이지 새로고침 없이 즉시 전환할 수 있습니다.
  - `Intl.DateTimeFormat`으로 연월·요일·날짜·시각을 언어별로 표시하며, Google Calendar에서 불러온 일정 제목과 설명은 원문 그대로 유지합니다.
- **100% 로컬 전용 & 오프라인 복원력**
  - Python FastAPI 백엔드는 `127.0.0.1:18420`에만 바인딩되며 외부 개발자 서버로 데이터를 전송하지 않습니다.
  - OAuth 토큰은 Windows DPAPI(`CryptProtectData`)로 로컬 암호화 저장되며, SQLite(WAL) + `localStorage` 2단계 캐시로 오프라인 상태에서도 마지막 일정을 표시합니다.

---

## 프로젝트 구조

```text
google-calendar-widget/
├── wallpaper/              # 위젯 & Wallpaper Engine 프론트엔드 (HTML/CSS/JS)
│   ├── css/                # 디자인 토큰(tokens.css) 및 반응형 유리 레이아웃(calendar.css)
│   ├── js/                 # 달력 엔진, 렌더러, 설정 패널, i18n 엔진
│   └── locales/            # 다국어 번역 번들 (ko.json, en.json)
├── widget/                 # Windows 투명 데스크톱 위젯 래퍼 (pywebview + pystray + Win32)
├── backend/                # Python FastAPI 로컬 백엔드 (127.0.0.1 전용, 다중 계정 OAuth/SQLite)
├── scripts/                # 실행 및 Windows 부팅 자동 실행 등록 스크립트
├── docs/                   # GitHub Pages 사이트, 개인정보처리방침, OAuth/자동실행 가이드
├── tests/                  # pytest 자동화 테스트 (보안, 캐시, 정규화, 동기화, 설정 API)
└── .gitignore              # 비밀정보(.env, client_secret.json, token.dpapi, db, logs) 제외
```

---

## 빠른 시작

### 1. 저장소 클론 및 패키지 설치
```powershell
git clone https://github.com/evev2345-cpu/google-calendar-widget.git
cd google-calendar-widget
python -m venv .venv
.\.venv\Scripts\pip.exe install -r backend\requirements.txt
.\.venv\Scripts\pip.exe install -r widget\requirements.txt
```

### 2. Google OAuth 설정 및 계정 연결
1. [`docs/GOOGLE_OAUTH_SETUP.md`](docs/GOOGLE_OAUTH_SETUP.md)를 따라 데스크톱 앱용 `client_secret.json`을 발급받아 `data/client_secret.json`에 배치합니다.
2. 로컬 백엔드를 실행합니다:
   ```bat
   scripts\start-backend.bat
   ```
3. 브라우저에서 **`http://127.0.0.1:18420/setup`** 에 접속해 **+ Google 계정 추가**로 계정을 연결하고 표시할 캘린더를 선택합니다.

### 3. 데스크톱 위젯 실행 & 부팅 자동 실행
- **수동 실행**: `scripts\start-widget.bat` (또는 창 없이 실행: `scripts\run-widget-hidden.vbs`)
- **Windows 부팅 시 자동 실행 등록** (백엔드 + 위젯):
  ```powershell
  powershell -ExecutionPolicy Bypass -File .\scripts\install-autostart.ps1 -StartNow
  powershell -ExecutionPolicy Bypass -File .\scripts\install-widget-autostart.ps1 -StartNow
  ```
- **자동 실행 해제**:
  ```powershell
  powershell -ExecutionPolicy Bypass -File .\scripts\uninstall-autostart.ps1
  powershell -ExecutionPolicy Bypass -File .\scripts\uninstall-widget-autostart.ps1
  ```
- **위젯 조작**: 우측 하단 `⚙` 설정 버튼 또는 시스템 트레이 아이콘 우클릭 메뉴에서 이동/크기 조절, 언어, 텍스트 크기, 유리 질감, Google 연결 설정(`/setup`)을 제어할 수 있습니다.
- *(선택)* Wallpaper Engine 웹 배경화면으로도 직접 적용 가능합니다: [`docs/WALLPAPER_ENGINE_SETUP.md`](docs/WALLPAPER_ENGINE_SETUP.md)

---

## 보안 설계 원칙

- 백엔드는 `127.0.0.1` 이외의 호스트(`0.0.0.0` 등) 바인딩을 시작 단계에서 차단합니다.
- OAuth 스코프는 읽기 전용(`https://www.googleapis.com/auth/calendar.readonly`)만 사용합니다.
- 토큰은 Windows DPAPI로 암호화되어 `data/token.dpapi`에만 저장되며, 프론트엔드나 API 응답에 절대 노출되지 않습니다.

---

## 테스트 실행

```powershell
.\.venv\Scripts\pytest.exe -v
```
