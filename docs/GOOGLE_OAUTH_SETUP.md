# Google Calendar OAuth 2.0 설정 가이드

Desktop Calendar Glass는 사용자 로컬 PC의 `127.0.0.1:18420` 백엔드에서 직접 Google OAuth 2.0 인증을 처리합니다.

---

## 1. Google Cloud 프로젝트 및 Calendar API 활성화
1. [Google Cloud Console](https://console.cloud.google.com/)에 접속해 새 프로젝트를 생성하거나 기존 프로젝트를 선택합니다.
2. **API 및 서비스 → 라이브러리**로 이동합니다.
3. **Google Calendar API**를 검색해 **사용(Enable)**을 클릭합니다.

---

## 2. OAuth 동의 화면 구성
1. **API 및 서비스 → OAuth 동의 화면**으로 이동합니다.
2. User Type을 **외부(External)**(개인 Google 계정 사용 시)로 선택합니다.
3. 앱 이름(예: `Desktop Calendar Glass`), 사용자 지원 이메일, 개발자 연락처 이메일을 입력합니다.
4. **범위(Scopes)** 단계에서 다음 읽기 전용 스코프를 추가합니다:
   - `https://www.googleapis.com/auth/calendar.readonly`
5. **테스트 사용자(Test users)** 단계에서 본인의 Google 계정 이메일을 반드시 추가합니다.

> **주의 (Testing 상태 7일 만료):**  
> Google Cloud 앱 게시 상태가 **테스트 중(Testing)** 인 경우, 발급된 Refresh Token이 **7일 후 자동 만료(`invalid_grant`)** 됩니다.  
> 만료되면 배경화면에 `재인증 필요` 상태가 표시되며 `http://127.0.0.1:18420/setup`에서 다시 로그인해야 합니다.

---

## 3. OAuth 클라이언트 ID 발급 및 배치
1. **API 및 서비스 → 사용자 인증 정보 → + 사용자 인증 정보 만들기 → OAuth 클라이언트 ID**를 선택합니다.
2. 애플리케이션 유형으로 **데스크톱 앱(Desktop app)** 을 선택합니다.  
   *(주의: **웹 애플리케이션** 유형을 선택했다면 승인된 리디렉션 URI에 `http://127.0.0.1:18420/auth/callback`을 정확히 추가해야 합니다. 데스크톱 앱 유형은 루프백 리디렉션을 기본 허용합니다.)*
3. 생성 후 **JSON 다운로드**를 클릭합니다.
4. 다운로드한 파일 이름을 `client_secret.json`으로 변경해 프로젝트의 다음 위치에 저장합니다:
   ```text
   <프로젝트 루트>\data\client_secret.json
   ```

---

## 4. Google 계정 로그인 및 캘린더 선택
1. `scripts\start-backend.bat` (또는 자동 실행 태스크)로 로컬 백엔드를 실행합니다.
2. 시스템 기본 브라우저(Chrome/Edge 등)에서 **`http://127.0.0.1:18420/setup`** 을 엽니다.
   > Wallpaper Engine 내부 웹뷰는 Google 보안 정책상 OAuth 로그인이 차단되므로 반드시 일반 브라우저에서 로그인합니다.
3. **Google 계정 연결** 버튼을 눌러 동의 후 `http://127.0.0.1:18420/setup?connected=1`로 돌아오면 완료입니다.
4. 하단 목록에서 배경화면에 통합 표시할 여러 Google 캘린더를 체크한 뒤 **선택 저장**을 누릅니다.
