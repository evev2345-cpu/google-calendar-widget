# Google Calendar OAuth 2.0 설정 가이드

Desktop Calendar Glass는 사용자 로컬 PC의 `127.0.0.1:18420` 백엔드에서 직접 Google OAuth 2.0 인증을 처리합니다.

---

## 1. Google Cloud 프로젝트 생성 및 Calendar API 활성화
1. [Google Cloud Console](https://console.cloud.google.com/)에 접속해 **새 프로젝트**를 생성합니다.
2. **API 및 서비스 → 라이브러리**로 이동합니다.
3. **Google Calendar API**를 검색해 **사용(Enable)**을 클릭합니다.

---

## 2. Google Auth Platform (OAuth 동의 화면) 구성
1. 좌측 메뉴 **Google Auth Platform → 브랜딩(Branding)**으로 이동해 앱 이름(예: `Desktop Calendar Glass`)과 지원 이메일을 입력합니다.
2. **대상(Audience)**에서 사용자 유형을 **외부(External)**로 선택합니다.
3. **데이터 액세스(Data Access)**에서 다음 스코프를 추가합니다:
   - `https://www.googleapis.com/auth/calendar.readonly`
   - `https://www.googleapis.com/auth/calendar.events`
4. 테스트 상태로 사용하는 경우, **대상(Audience) → 테스트 사용자(Test users)**에 연결할 모든 Google 계정 이메일(개인/학교/회사 등)을 추가합니다.

> **참고 (테스트 상태 7일 만료):**  
> 게시 상태가 **테스트 중(Testing)**인 경우 발급된 Refresh Token은 **7일 후 만료(`invalid_grant`)**됩니다.  
> 만료되면 위젯에 `재인증 필요`가 표시되며 `http://127.0.0.1:18420/setup`에서 다시 로그인할 수 있습니다.

---

## 3. OAuth 클라이언트 ID 발급 및 배치
1. **Google Auth Platform → 클라이언트(Clients) → 클라이언트 만들기**를 선택합니다.
2. 애플리케이션 유형으로 **데스크톱 앱(Desktop app)**을 선택합니다.  
   *(주의: **웹 애플리케이션** 유형을 선택했다면 승인된 리디렉션 URI에 `http://127.0.0.1:18420/auth/callback`을 정확히 추가해야 합니다. 데스크톱 앱 유형은 루프백 리디렉션을 기본 허용합니다.)*
3. 생성 후 **JSON 다운로드**를 클릭합니다.
4. 다운로드한 파일 이름을 `client_secret.json`으로 변경해 프로젝트의 다음 위치에 저장합니다:
   ```text
   <프로젝트 루트>\data\client_secret.json
   ```

---

## 4. 다중 Google 계정 로그인 및 캘린더 선택
1. `scripts\start-backend.bat` (또는 자동 실행 예약 작업)로 로컬 백엔드를 실행합니다.
2. 일반 브라우저(Chrome/Edge 등)에서 **`http://127.0.0.1:18420/setup`** 을 엽니다.
3. **+ Google 계정 추가** 버튼을 눌러 계정을 연결합니다. 여러 계정을 연결하려면 같은 버튼을 눌러 추가 로그인하면 됩니다.
4. 하단 목록에서 위젯에 표시할 캘린더를 체크한 뒤 **선택 저장**을 누릅니다.
