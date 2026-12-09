rclone 설정 작업 기록
2026-12-09 · Windows 11 x64
기준 문서: rclone설정법.html의 「Rclone 세팅」 및 「Rclone Manager 세팅」

1. 사전 확인
   - PowerShell의 PATH에서 rclone을 찾지 못했다. 사용자 기본 설정 파일
     %APPDATA%\rclone\rclone.conf와 RCLONE_CONFIG 환경 변수도 없었다.
   - OS 아키텍처가 X64임을 확인하고 공식 다운로드 페이지에서 v1.76.0을 확인했다.
     https://rclone.org/downloads/

2. 다운로드 및 실행 확인
   - 공식 Windows AMD64 ZIP과 같은 릴리스의 SHA256SUMS를 임시 폴더에 받았다.
     https://downloads.rclone.org/v1.76.0/rclone-v1.76.0-windows-amd64.zip
     https://downloads.rclone.org/v1.76.0/SHA256SUMS
   - Get-FileHash -Algorithm SHA256 결과가 배포 체크섬과 일치했다.
     8B4FD2737ADE4E70C057EF4A49DEB7CFFE94B0FB9D7587C189D149823F21A1DC
   - 압축을 푼 위치는 %LOCALAPPDATA%\Programs\rclone\rclone-v1.76.0-windows-amd64다.
     이 위치를 작업 디렉터리로 삼아 .\rclone.exe version을 실행했다.
     rclone v1.76.0, windows/amd64, 종료 코드 0을 확인했다.
   - .\rclone.exe config file로 기본 설정 위치가 %APPDATA%\rclone\rclone.conf임을 확인했다.
   - 임시 다운로드 ZIP과 체크섬 파일을 정리했다.

3. B2 대화형 설정 재현
   - 기본 설정 대상으로 .\rclone.exe config에 n, b2game, b2까지만 입력했다.
     account 입력란에 도달했고, 입력 종료로 EOF가 발생했다. 기본 설정 파일은 생성되지 않았다.
   - 별도의 임시 설정 파일과 테스트용 문자열을 써서 아래 순서를 끝까지 재현했다.
       신규 remote              n
       name                    b2game
       Storage                 b2
       account                 B2 Application Key ID (applicationKeyId)
       key                     같은 키 쌍의 B2 Application Key (applicationKey)
       hard_delete             Enter (기본값 false)
       Edit advanced config?   n
       Keep this remote?       y
       종료                     q
   - 임시 설정에서 config 종료 코드 0과 listremotes --long의 b2game: b2를
     확인했다. 임시 설정 파일을 삭제했고 기본 설정 파일이 여전히 없음을 확인했다.
   - 원본 HTML은 key도 키 ID로 설명한다. 위 매핑은 실제 rclone 입력란과 공식 문서에 따른다.
     https://rclone.org/b2/#application-keys

4. 실제 계정 연결
   - 실행 파일 폴더에서 별도 PowerShell 창을 열어 대화형 config를 실행했다.
     첫 프로세스 확인이 실행보다 빨라 직접 실행을 한 번 더 시도했다.
     두 프로세스가 모두 실행된 것을 확인해 두 번째만 닫고 첫 PowerShell 창을 사용했다.
   - 사용자가 위 3번의 순서대로 로컬 창에서 직접 입력하고 y로 저장한 뒤 q로 종료했다.
   - listremotes --long에서 b2game: b2를 확인했다.
   - .\rclone.exe lsf b2game:을 실행했다. Backblaze 계정 인증 단계에서
     첫 시도에서 401 bad_auth_token을 반환했다. 복구 후 검증은 13번에 기록했다.
   - 별도 임시 설정에서 config의 e → b2game으로 기존 remote를 편집하고
     account, key를 다시 입력할 수 있음을 재현했다. 검증용 파일은 정리했다.
     사용자가 실제 설정을 편집할 때도 같은 키 쌍의 ID와 키를 로컬에 입력한다.

5. Rclone Manager 설치
   - 원본 HTML의 GitHub Releases와 GitHub API에서 Windows x64용 v0.3.8 배포판을 확인했다.
     https://github.com/Zarestia-Dev/rclone-manager/releases/tag/v0.3.8
   - 직접 다운로드와 실행을 한 번에 요청한 첫 시도는 실행 정책으로 차단됐다.
     WinGet에서 동일 버전 패키지를 확인했다. 공식 x64 MSI와 같은 SHA-256이었다.
     77315752C128C81A776DE8C14FA1C9CBAE7A66B3CDC6BA6A656B3A4B4A2DF953
   - 실행한 설치 명령
     winget install --id RClone-Manager.rclone-manager --exact --version 0.3.8 --source winget --silent --accept-package-agreements --accept-source-agreements --disable-interactivity
   - WinGet이 MSI 해시를 검증하고 설치를 완료했다. 설치 등록에서 버전 0.3.8을
     확인하고 %ProgramFiles%\RClone Manager\rclone-manager.exe를 실행했다.

6. Rclone Manager 초기 마법사
   - Welcome → Next, Powerful Features → Next.
   - Install Rclone → Existing → 2번에서 푼 rclone.exe의 전체 경로를 입력했다.
     Test에서 Valid binary를 확인하고 Use This Binary를 눌렀다.
   - Install Mount Plugin → I won't use mount → Next.
     원본 HTML의 이번 작업은 전송 설정까지이므로 선택 사항인 마운트 드라이버를 건너뛰었다.
   - Select Rclone Config → Default → Next. 기본 rclone.conf를 사용했다.
   - Choose Primary UI → 기본값 Classic Dashboard → Next → Get Started.
   - Local 대시보드의 Quick Remote Access에 b2game (B2)이 표시됐다.

7. Rclone Manager 전송 옵션
   - 오른쪽 위 메뉴 → Advanced Settings → Rclone Flags → 검색.
   - Transfers 검색 → Main > General → 기본값 4에서 빼기 버튼을 두 번 눌러 2로 저장.
   - Checkers 검색 → Main > General → 기본값 8을 4로 입력하고 Tab으로 값 저장.
   - Progress 검색 → Main > General → Progress (--progress, CLI 약칭 -P) 활성화.
   - 메뉴에서 각 저장 알림을 확인했다. Manager 설정 파일
     %APPDATA%\com.rclone.manager\backend\profiles\default\backend.json에서
     main.Transfers=2, main.Checkers=4, main.Progress=true를 확인했다.
   - 설정 창을 닫고 대시보드로 돌아왔다. 실제 B2 연결 검증은 13번의 목록 조회로 진행했다.

8. 이후 원클릭 제작 시 표시할 안내
   - 현재는 실제 동작 기록만 작성했다. 이후 제작할 때는 B2 Application Key ID와
     같은 쌍의 Application Key를 어디서 입력하는지 안내하고 사용자가 직접 입력하도록 한다.
   - 단계별 설치 및 검증 결과를 표시한다. 로컬에 remote가 등록된 것과 B2 인증 및
     버킷 목록 조회가 성공한 것은 각각 확인한다.
   - 키 실값이나 rclone.conf 내용은 작업 기록이나 배포 파일에 포함하지 않는다.

9. 실제 B2 연결 재시도 준비
   - 별도 로컬 창에서 rclone config를 다시 열었다. 기존 b2game을 편집한 뒤
     lsf b2game:을 다시 실행할 수 있도록 사용자 키 입력을 기다린다.
   - 임시 설정에 테스트용 키 쌍을 저장하고 아래 편집 절차로 두 값이
     모두 교체되는지 다시 확인했다. config 종료 코드는 0이었다.
     확인 후 임시 설정 파일을 삭제했다. 실제 B2 재인증 결과는 13번에 기록했다.

10. 기존 b2game의 키를 다시 입력하는 절차
    1) 같은 Backblaze B2 앱 키의 keyID와 applicationKey를 준비한다.
       기존 시크릿을 보관하지 않았거나 키가 만료 또는 폐기된 경우에는
       Backblaze 콘솔 → B2 Cloud Storage → Application Keys →
       Add a New Application Key에서 대상 버킷과 작업에 필요한 권한을 선택한다.
       Create New Key 후 나타난 두 값을 안전하게 보관한다.
       applicationKey는 생성할 때 한 번만 표시된다.
       특정 버킷으로 제한한 키로 루트 버킷 목록을 조회하려면
       해당 키에 Allow List All Bucket Names가 필요할 수 있다.
       https://www.backblaze.com/docs/cloud-storage-create-and-manage-app-keys
    2) 열어 둔 로컬 rclone config 창의 메뉴에서 e → b2game을 입력한다.
       창을 닫았다면 rclone.exe가 있는 폴더의 PowerShell에서 .\rclone.exe config를 실행한다.
    3) account에 keyID, key에 같은 쌍의 applicationKey를 각각 새로 입력한다.
       따옴표나 앞뒤 공백 없이 값만 복사한다. 두 입력란에서 Enter만 누르면
       기존 값이 유지되므로 각 새 값을 입력한 뒤 Enter를 누른다.
       https://rclone.org/b2/#application-keys
    4) hard_delete는 Enter, Edit advanced config?는 n,
       Keep this remote?는 y, 메인 메뉴에서 q를 입력한다.
    5) rclone.exe 폴더에서 .\rclone.exe lsf b2game:을 실행하고
       안내서에 적힌 버킷이 표시되는지 확인한다. 버킷 목록 권한이 제한된 키라면
       .\rclone.exe lsf b2game:<버킷이름>으로 대상 버킷을 직접 조회한다.
       빈 버킷에서는 목록 출력이 없어도 종료 코드 0이면 조회가 성공한 것이다.
    6) 401이 계속되면 두 값이 같은 쌍인지, 값 전체를 복사했는지,
       해당 키가 만료되거나 폐기되지 않았는지 확인한다.
       권한 오류라면 대상 버킷과 목록 권한을 확인한다.
       https://www.backblaze.com/apidocs/introduction-to-the-partner-api

11. 원클릭 제작 시 인증 실패 처리
    - 키 입력 후 읽기 전용 목록 조회를 수행하고 종료 코드와 오류 유형을 확인한다.
    - 계정 인증 단계의 401은 키 쌍 확인 안내와 함께 두 값을 다시 입력할 수 있게 한다.
      인증 후 버킷 조회 권한 오류는 대상 버킷 및 목록 권한 안내를 표시한다.
    - 재시도 과정에서 rclone이나 Manager를 다시 설치하지 않는다.
      이미 동작하는 원격이 있으면 새 키가 검증될 때까지 기존 설정을 보존한다.
    - 진행 화면과 로그에는 실패한 단계, 오류 코드, 재시도 결과를 남긴다.
      키 값이나 그것이 포함된 명령줄, 터미널 출력, 설정 파일은 남기지 않는다.

12. 실제 재입력 중 관찰된 오류와 복구
    - PowerShell의 PS ...>에서 e를 입력해 CommandNotFoundException이 발생했다.
      e는 .\rclone.exe config를 실행한 후 보이는 rclone 메뉴의 선택지다.
    - PowerShell에서 rclone config는 PATH에 rclone이 없어 실패했다.
      사용자는 실행 파일 폴더에서 .\rclone config로 메뉴에 들어갔다.
    - e → b2game으로 편집을 열고 자격 증명 입력란을 통과했다.
      Edit advanced config?에서 y를 선택하고 endpoint에 q를 입력하자
      종료되지 않고 다음 고급 항목인 versions로 넘어갔다.
    - 임시 설정에서 같은 동작을 재현하고 versions에서 추가 입력을 중단했다.
      종료 코드는 1이었고 기존 설정 파일에 endpoint 값이 이미 기록되어 있었다.
      이 버전의 편집에서는 중간에 나가도 입력한 값이 남을 수 있다.
    - 복구 순서
      1) versions>에서 Ctrl+C를 눌러 PS ...> 프롬프트로 돌아간다.
      2) 실행 파일 폴더에서 .\rclone.exe config update b2game endpoint= --no-output
         명령으로 잘못 입력된 endpoint를 비운다.
      3) 임시 설정에서 위 명령의 종료 코드 0, endpoint 초기화, 두 키 값 유지가
        확인됐다. 실제 환경에서는 사용자가 로컬 창에서 복구를 진행했다.
      4) .\rclone.exe config → e → b2game → 새 키 ID → 새 시크릿 →
         hard_delete에서 Enter → Edit advanced config?에서 n →
         Keep this remote?에서 y → 메인 메뉴에서 q.
      5) .\rclone.exe lsf b2game:으로 버킷 조회를 재시도한다.
    - 편집 시작 화면에 기존 자격 증명이 표시됐고 사용자가 공유한 출력에 포함됐다.
      기록에는 키 값과 원본 출력을 복사하지 않았다. 공개된 값과 일치하는 키는
      Backblaze Application Keys에서 폐기하고 새 키 쌍으로 교체한다.
    - 원클릭 제작 때는 콘솔 입력과 메뉴 선택을 구분하고, 오류 시 기존 설정에
      중간 입력이 남지 않도록 별도 설정에서 값을 검증한 뒤 반영한다.

13. 복구 후 실제 B2 연결 검증
    - 사용자가 로컬에서 재설정을 마쳤다고 보고했다. 키 실값은 수집하지 않았다.
    - .\rclone.exe listremotes --long에서 b2game: b2를 확인했다.
    - .\rclone.exe lsf b2game: --contimeout 10s --timeout 20s --retries 1 --low-level-retries 1
      명령이 종료 코드 0을 반환했고, 원본 HTML의 예상 버킷
      sophieneuenmuller04403/이 목록에 있었다. 실제 계정 인증과 버킷 조회가 성공했다.
    - Manager의 저장된 설정에서 Transfers=2, Checkers=4, Progress=true를 재확인했다.
    - 연결 검증은 읽기 전용으로 진행했다. 작업 기록의 설치, 수동 입력, 실패,
      오입력 복구, Manager 설정과 최종 조회 결과를 확인했다.

14. Windows 원클릭 EXE 제작 및 검증
    - dist\RcloneSetup.exe를 제작했다. Windows x64와 ARM64의 네이티브 아키텍처를
      판별하고, 실행 시 각 공식 GitHub 최신 안정 릴리스에서 맞는 파일을 고른다.
      ZIP 및 MSI를 내려받을 때 공식 SHA-256과 대조한다.
    - rclone을 사용자 프로그램 폴더에 준비하고 버전을 확인한다. Manager가 설치돼 있지
      않거나 이전 버전이면 공식 MSI를 실행한다. 필요한 경우 Windows 설치 승인을 요청한다.
    - 마스킹된 입력란에서 키 ID와 시크릿을 받는다. 인수나 로그에 키를 쓰지 않는다.
      먼저 메모리 설정에서 읽기 전용 버킷 조회를 한다. 401 또는 버킷 권한 오류면
      이전 설정을 보존한다. 접근 검증 후 임시 설정을 작성하고 재조회한 뒤 반영한다.
    - rclone 기본 설정 또는 사용자가 지정한 설정을 Manager에 연결하고
      Transfers=2, Checkers=4, Progress=true를 저장한다.
      기존 설정과 다른 부분을 저장하려는데 Manager가 열려 있으면 트레이 종료를 안내한다.
    - 실행 내역은 %LOCALAPPDATA%\RcloneSetup\setup.log에 남는다.
      소스는 src, 다시 빌드하는 명령은 PowerShell에서 .\build.ps1이다.
    - 이 PC에서 최종 EXE를 빌드하고 창이 열리는지 확인했다. x64 공식 패키지 다운로드 및
      체크섬 검증, ARM64 패키지 선택, 실제 B2 401 안내를 확인했다. 기존 실제 설정 파일의
      수정 시각이 그대로였고 b2game의 실제 버킷 조회가 계속 성공했다.
    - 임시 설정의 성공 경로에서 새 원격 저장, 다른 원격 보존, 잘못된 endpoint 초기화,
      버킷 범위 키 처리, 원자적 교체, 같은 입력의 재실행, 실패 시 보존을 검증했다.
      Manager 설정 생성과 병합은 별도 테스트 디렉터리에서 검증했다.
    - 실제 유효 키를 EXE에 다시 입력하거나 새 Windows 환경에 MSI를 재설치하는
      전체 실행은 수행하지 않았다.
