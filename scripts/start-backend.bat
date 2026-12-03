@echo off
setlocal
set "REPO_ROOT=%~dp0.."
pushd "%REPO_ROOT%" || exit /b 1

if not exist ".venv\Scripts\python.exe" (
    echo [ERROR] Python virtual environment ^(.venv^) was not found.
    echo Run: python -m venv .venv ^&^& .venv\Scripts\pip.exe install -r backend\requirements.txt
    popd
    exit /b 1
)

echo Starting Desktop Calendar Glass backend on http://127.0.0.1:18420 ...
".venv\Scripts\python.exe" "backend\run_server.py"
set "EXIT_CODE=%ERRORLEVEL%"
popd
exit /b %EXIT_CODE%
