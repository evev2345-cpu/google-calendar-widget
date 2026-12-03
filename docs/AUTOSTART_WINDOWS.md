# Windows 부팅 시 자동 실행 설정 가이드

로컬 백엔드(`127.0.0.1:18420`)가 Windows 로그인 시 콘솔 창 없이 백그라운드에서 자동 시작되도록 설정하는 방법입니다.

---

## 1. 자동 실행 등록
PowerShell에서 프로젝트 루트로 이동한 뒤 아래 명령을 실행합니다(일반 사용자 권한으로 실행 가능):

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\install-autostart.ps1 -StartNow
```

등록되는 작업 스케줄러 정보:
- **작업 이름**: `DesktopCalendarGlassBackend`
- **트리거**: 현재 사용자 로그온 시(`AtLogOn`)
- **실행 방식**: `wscript.exe` → `scripts\run-backend-hidden.vbs` → `.venv\Scripts\pythonw.exe backend\run_server.py` (검은 터미널 창 없음)
- **중복 방지**: 이미 `127.0.0.1:18420/api/health`가 응답 중이면 새 프로세스는 즉시 정상 종료됩니다.

`-StartNow` 옵션을 붙이면 등록과 동시에 백엔드를 바로 시작합니다.

---

## 2. 동작 확인
### 작업 스케줄러 상태 확인
```powershell
Get-ScheduledTask -TaskName DesktopCalendarGlassBackend | Format-List TaskName, State
```

### 백엔드 헬스 체크
```powershell
Invoke-RestMethod http://127.0.0.1:18420/api/health
```

### 로그 파일 확인
실행 로그는 콘솔 대신 다음 파일에 로테이션(최대 2MB × 3개) 기록됩니다:
```text
<프로젝트 루트>\logs\backend.log
```

---

## 3. 자동 실행 해제 및 수동 실행
- **자동 실행 등록 해제**:
  ```powershell
  powershell -ExecutionPolicy Bypass -File .\scripts\uninstall-autostart.ps1
  ```
- **디버깅용 수동 실행 (콘솔 로그 표시)**:
  ```bat
  scripts\start-backend.bat
  ```
