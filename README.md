# Desktop Calendar Glass

Windows용 **Wallpaper Engine**에서 실행되는 **Dark Glassmorphism 스타일 Google Calendar 월간 달력 배경화면**입니다.

- **중앙 80% 레이아웃 / 좌우 10% 여백**: 짙은 남색 배경 위 반투명 유리 패널, 파란색·보라색 강조, 오늘 날짜 파란색 테두리 강조
- **다중 해상도 대응**: FHD(`1920×1080`), QHD(`2560×1440`), 4K(`3840×2160`) 자동 스케일링 및 셀 높이에 따른 동적 `+N` 요약
- **로컬 전용 아키텍처**: Python FastAPI 백엔드는 `127.0.0.1:18420`에만 바인딩되며, Google OAuth 토큰은 Windows DPAPI로 로컬 암호화 저장되어 프론트엔드에 노출되지 않습니다.
- **오프라인 복원력**: SQLite(WAL) 캐시 + 브라우저 `localStorage` 2단계 폴백으로 네트워크 장애나 백엔드 일시 중단 시에도 마지막 일정을 표시합니다.

---

## 프로젝트 구조

```text
google-calander-wallpaper/
├── wallpaper/          # Wallpaper Engine Web Wallpaper 프론트엔드 (HTML/CSS/JS)
├── backend/            # Python FastAPI 로컬 백엔드 (127.0.0.1 전용)
├── scripts/            # Windows 실행 및 부팅 자동 실행 스크립트
├── docs/               # Google OAuth / Wallpaper Engine / 자동 실행 가이드
├── tests/              # pytest 자동화 테스트
├── .env.example        # 환경 설정 템플릿
└── .gitignore          # 비밀정보(.env, client_secret.json, token.dpapi, db, logs) 제외
```

---

## 빠른 시작

### 1. Python 가상환경 및 패키지 설치
```powershell
python -m venv .venv
.\.venv\Scripts\pip.exe install -r backend\requirements.txt
```

### 2. 더미 일정으로 UI만 먼저 확인하기
- `wallpaper/index.html` 파일을 Chrome/Edge로 직접 열거나, Wallpaper Engine에 불러오면 백엔드 연결 없이도 내장 더미 일정으로 UI를 확인할 수 있습니다.

### 3. Google OAuth 설정 및 계정 연결
1. [`docs/GOOGLE_OAUTH_SETUP.md`](docs/GOOGLE_OAUTH_SETUP.md)를 따라 `client_secret.json`을 발급받아 `data/client_secret.json`에 저장합니다.
2. 백엔드를 실행합니다:
   ```bat
   scripts\start-backend.bat
   ```
3. 브라우저에서 **`http://127.0.0.1:18420/setup`** 에 접속해 **Google 계정 연결** 및 표시할 캘린더를 선택합니다.

### 4. Wallpaper Engine 적용 또는 데스크톱 위젯 모드
- Wallpaper Engine 배경화면으로 적용: [`docs/WALLPAPER_ENGINE_SETUP.md`](docs/WALLPAPER_ENGINE_SETUP.md)
- Windows 부팅 시 백엔드 자동 실행: [`docs/AUTOSTART_WINDOWS.md`](docs/AUTOSTART_WINDOWS.md)

### 5. 데스크톱 위젯 모드 (Wallpaper Engine 위에 띄우기)
기존 Wallpaper Engine 배경화면(움직이는 영상/씬 등)을 유지한 채 그 위에 투명 유리 달력만 올려둘 수 있습니다.
- 수동 실행: `scripts\start-widget.bat` (또는 `scripts\run-widget-hidden.vbs`)
- Windows 부팅 시 위젯 자동 실행 등록:
  ```powershell
  powershell -ExecutionPolicy Bypass -File .\scripts\install-widget-autostart.ps1 -StartNow
  ```
- 자동 실행 해제: `.\scripts\uninstall-widget-autostart.ps1`
- 시스템 트레이 아이콘 우클릭 메뉴에서 **이동 / 크기 조절 모드**, **기본 위치로 복원 (중앙 80%)**, **설정 열기 (/setup)**, **새로고침**, **종료**를 제어할 수 있습니다.

---

## 보안 설계 원칙
- 로컬 백엔드는 `127.0.0.1` 이외의 호스트(`0.0.0.0` 등) 바인딩을 설정 검증 단계에서 차단합니다.
- OAuth 스코프는 읽기 전용(`https://www.googleapis.com/auth/calendar.readonly`)만 요청합니다.
- 토큰은 Windows `CryptProtectData`(DPAPI)로 암호화되어 `data/token.dpapi`에 저장되며, API 응답과 프론트엔드에 절대 전달되지 않습니다.

---

## 테스트 실행
```powershell
.\.venv\Scripts\pytest.exe -v
```
