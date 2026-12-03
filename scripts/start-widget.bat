@echo off
setlocal
set "REPO_ROOT=%~dp0.."
pushd "%REPO_ROOT%" || exit /b 1

if not exist ".venv\Scripts\python.exe" (
    echo [ERROR] Python virtual environment ^(.venv^) was not found.
    popd
    exit /b 1
)

echo Starting Desktop Calendar Glass Widget...
".venv\Scripts\python.exe" "widget\run_widget.py"
set "EXIT_CODE=%ERRORLEVEL%"
popd
exit /b %EXIT_CODE%
