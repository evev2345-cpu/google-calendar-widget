<p align="center">
  <img src="docs/icon-120.png" alt="Desktop Calendar Glass 아이콘" width="84" />
</p>

<h1 align="center">Desktop Calendar Glass</h1>

<p align="center">
  <strong>Windows용 순수 네이티브 Liquid Glass 월간 Google 캘린더 바탕화면 위젯</strong><br/>
  Python 불필요 · WebView2 불필요 · 단일 C# WPF 프로세스 (메모리 ~95 MB, 대기 CPU 0%)
</p>

<p align="center">
  <a href="https://github.com/evev2345-cpu/google-calendar-widget/releases/latest/download/DesktopCalendarGlass-Windows.zip"><strong>v2.0.0 다운로드 (Windows x64)</strong></a> ·
  <a href="https://evev2345-cpu.github.io/google-calendar-widget/"><strong>공식 웹페이지</strong></a> ·
  <a href="README.md"><strong>English README</strong></a> ·
  <a href="https://evev2345-cpu.github.io/google-calendar-widget/privacy.html">개인정보처리방침</a>
</p>

---

## 미리보기

<p align="center">
  <img src="docs/assets/preview-full.png" alt="Desktop Calendar Glass 3D Liquid Glass 미리보기" width="880" />
</p>

| 미니 컬러바 위젯 모드 (`320×300`) | 실시간 Liquid Glass 설정창 |
| :---: | :---: |
| <img src="docs/assets/preview-compact.png" alt="미니 컬러바 위젯 모드" width="430" /> | <img src="docs/assets/preview-settings.png" alt="실시간 설정창" width="430" /> |

---

## v2.0 주요 변화

v2.0은 **순수 네이티브 C# WPF (.NET 8)**로 전면 재작성되어 리소스 사용량을 대폭 줄였습니다.

| 항목 | v1.0 (Python + WebView2) | v2.0 (순수 네이티브 C# WPF) |
| --- | --- | --- |
| 프로세스 수 | 약 10개 | **1개** |
| Private 메모리 | 약 392 MB | **약 95 MB (-75%)** |
| 유휴 CPU | 약 0.5~1% | **0.0%** |
| 사전 설치 | Python + WebView2 | **없음 (단일 실행 파일 `.exe`)** |

---

## 핵심 기능

- **3D Liquid Glass & 기본 유리 테마 (다크 / 라이트)**: 3중 입체 크리스탈 테두리, 사선 거울 반사광, 모서리 반짝임, 인셋 컬러바 일정 카드, 명암이 섞인 배경화면용 역색상 가독성 후광, 불투명도·광택 실시간 조절 지원
- **미니 컬러바 위젯 모드**: 최소 `320×300`까지 자유롭게 축소 가능하며, 소형 크기에서는 글자 대신 깔끔한 컬러 바로 자동 전환 (날짜 클릭 시 전체 일정 팝오버 유지)
- **Wallpaper Engine & Rainmeter 호환**: 움직이는 배경화면 위에 선명하게 표시되면서 일반 프로그램 창 아래(`HWND_BOTTOM`)로 고정되며, 바탕화면 아이콘 클릭도 방해하지 않음
- **원클릭 일정 추가 · 삭제**: 달력 날짜 칸을 1번 클릭하면 해당 날짜 팝오버가 열리며, `+ 일정 추가`(종일/시간 지정) 및 `×` 삭제가 Google 캘린더에 바로 반영됨
- **자동 기본 화면 복귀**: 설정창이나 일정 팝오버를 열었다가 바탕화면 빈 곳이나 다른 프로그램을 클릭하면 자동으로 깔끔한 기본 달력 화면으로 복귀
- **8방향 자유 이동 · 크기 조절**: 설정(`⚙`) 또는 트레이 메뉴에서 잠금 해제 후 상단 드래그 이동 및 상·하·좌·우 테두리/4개 모서리 크기 조절 지원
- **글자 크기 독립 조절 & 한/영 지원**: 전체 UI 글자 크기와 일정 글자 크기를 `75%~150%`로 따로 조절할 수 있으며, 창 크기에 맞춘 자동 스케일링과 한국어/영어 실시간 전환 지원
- **다중 Google 계정 OAuth 2.0 PKCE + DPAPI 암호화**: 여러 Google 계정을 연결할 수 있으며, 토큰은 Windows DPAPI로 로컬 암호화(`data/tokens_v2.dpapi`) 저장

---

## 빠른 시작 (릴리즈 다운로드)

1. **[DesktopCalendarGlass-Windows.zip](https://github.com/evev2345-cpu/google-calendar-widget/releases/latest/download/DesktopCalendarGlass-Windows.zip)** 파일을 받아 압축을 풉니다.
2. Google Cloud Console에서 발급받은 Desktop OAuth JSON 파일을 `data\client_secret.json` 위치에 넣습니다. (안내: [docs/GOOGLE_OAUTH_SETUP.md](docs/GOOGLE_OAUTH_SETUP.md))
3. **`DesktopCalendarGlass.exe`**를 실행합니다.
4. 우하단 설정(`⚙`) → **`+ Google 계정 추가`**를 눌러 로그인하면 바로 동기화됩니다.

---

## 소스에서 직접 빌드하기

Windows 10/11 + **.NET 8 SDK** 환경에서:

```powershell
# Release 빌드
dotnet build native-wpf\DesktopCalendarGlass.csproj -c Release

# 실행
.\native-wpf\bin\Release\net8.0-windows\DesktopCalendarGlass.exe

# 자체 포함 단일 실행 파일 릴리즈 zip 생성
.\scripts\build-release.ps1
```

### Windows 시작 시 자동 실행 등록

```powershell
# 자동 실행 등록 (작업 스케줄러)
.\scripts\install-widget-autostart.ps1

# 자동 실행 해제
.\scripts\uninstall-widget-autostart.ps1
```

---

## 프로젝트 구조

```text
├── native-wpf/
│   ├── App.xaml / App.xaml.cs          # 앱 수명주기, 시스템 트레이, 전역 마우스 훅, 오버레이 관리
│   ├── MainWindow.xaml / .xaml.cs      # Liquid Glass 달력 UI, 일정 팝오버, 설정, 8방향 리사이즈
│   ├── Interop/Win32Desktop.cs         # Win32 DWM 투명도, HWND_BOTTOM 고정, 아이콘 클릭 판별
│   ├── Services/
│   │   ├── GoogleAuthService.cs        # OAuth 2.0 PKCE + Windows DPAPI 암호화 저장소
│   │   ├── GoogleCalendarService.cs    # 다중 계정 동기화, 일정 추가/삭제, 오프라인 캐시
│   │   └── I18nService.cs              # 한국어 / 영어 다국어 로더
│   ├── Models/AppModels.cs             # 설정, 창 좌표, 캘린더·일정 모델
│   └── locales/                        # ko.json, en.json
├── scripts/
│   ├── build-release.ps1               # 단일 파일 릴리즈 zip 빌드 스크립트
│   ├── install-widget-autostart.ps1    # Windows 자동 실행 등록 스크립트
│   └── uninstall-widget-autostart.ps1  # 자동 실행 해제 스크립트
└── docs/                               # GitHub Pages 랜딩 페이지, 개인정보처리방침, OAuth 가이드
```

---

## 개인정보 및 보안

- 모든 OAuth 토큰은 **Windows DPAPI**(`CurrentUser` 범위)로 암호화되어 사용자 PC 내부(`data/tokens_v2.dpapi`)에만 저장됩니다.
- 별도의 외부 중계 서버나 텔레메트리 없이 공식 Google API(`accounts.google.com`, `oauth2.googleapis.com`, `www.googleapis.com`)와만 직접 통신합니다.
- 자세한 내용은 [개인정보처리방침](https://evev2345-cpu.github.io/google-calendar-widget/privacy.html) 및 [이용약관](https://evev2345-cpu.github.io/google-calendar-widget/terms.html)을 참고하세요.
