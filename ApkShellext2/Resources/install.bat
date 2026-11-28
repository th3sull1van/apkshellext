@ECHO OFF
ECHO #######################################################
ECHO ##            APK Shell Extension  2                 ##
ECHO ##                                                   ##
ECHO ##           http://www.apkshellext.com              ##
ECHO #######################################################

REM === Check for administrator privileges ===
net session >nul 2>&1
if not errorlevel 1 goto gotAdmin
if "%~1"=="1" goto elevateFailed
echo Requesting administrative privileges...
set "SCRIPT_PATH=%~f0"
powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath $env:SCRIPT_PATH -ArgumentList '1' -Verb RunAs"
exit /b

:elevateFailed
echo Cannot elevate administrator privilege.
echo Please try again with "Run as Administrator".
echo Installation failed.
pause
exit /b 1

:gotAdmin
set "SOURCE_DIR=%~dp0"
set "INSTALL_BASE=%ProgramFiles%"
if defined ProgramW6432 set "INSTALL_BASE=%ProgramW6432%"
set "INSTALL_DIR=%INSTALL_BASE%\ApkShellext2"
set "NEED_RESTART_EXPLORER=0"

set "FRAMEWORK=%windir%\Microsoft.NET\Framework"
if /i "%PROCESSOR_ARCHITECTURE%"=="AMD64" set "FRAMEWORK=%windir%\Microsoft.NET\Framework64"
if /i "%PROCESSOR_ARCHITEW6432%"=="AMD64" set "FRAMEWORK=%windir%\Microsoft.NET\Framework64"
if /i "%PROCESSOR_ARCHITECTURE%"=="ARM64" set "FRAMEWORK=%windir%\Microsoft.NET\Framework64"
if /i "%PROCESSOR_ARCHITEW6432%"=="ARM64" set "FRAMEWORK=%windir%\Microsoft.NET\Framework64"
set "DOTNETVERSION=v4.0.30319"
set "REGASM=%FRAMEWORK%\%DOTNETVERSION%\regasm.exe"

if not exist "%SOURCE_DIR%ApkShellext2.dll" goto missingDll
if not exist "%REGASM%" goto missingRegasm

pushd "%SOURCE_DIR%"

if /i "%SOURCE_DIR%"=="%INSTALL_DIR%\" goto registerDll

if not exist "%INSTALL_DIR%\ApkShellext2.dll" goto copyFiles

echo Existing installation detected at "%INSTALL_DIR%".
echo Stopping Explorer to unlock files for upgrade...
taskkill /F /IM explorer.exe >nul 2>&1
taskkill /F /IM dllhost.exe >nul 2>&1
set "NEED_RESTART_EXPLORER=1"
timeout /t 1 /nobreak >nul
"%REGASM%" /unregister "%INSTALL_DIR%\ApkShellext2.dll" >nul 2>&1

:copyFiles
echo Installing files to "%INSTALL_DIR%"...
if not exist "%INSTALL_DIR%" mkdir "%INSTALL_DIR%"
if errorlevel 1 goto copyFailed

copy /Y "%SOURCE_DIR%ApkShellext2.dll" "%INSTALL_DIR%\ApkShellext2.dll" >nul 2>&1
if not errorlevel 1 goto copyExtras

if "%NEED_RESTART_EXPLORER%"=="1" goto copyFailed
echo File is in use. Stopping Explorer to unlock files...
taskkill /F /IM explorer.exe >nul 2>&1
taskkill /F /IM dllhost.exe >nul 2>&1
set "NEED_RESTART_EXPLORER=1"
timeout /t 1 /nobreak >nul
copy /Y "%SOURCE_DIR%ApkShellext2.dll" "%INSTALL_DIR%\ApkShellext2.dll" >nul
if errorlevel 1 goto copyFailed

:copyExtras
if exist "%SOURCE_DIR%libwebp_x64.dll" copy /Y "%SOURCE_DIR%libwebp_x64.dll" "%INSTALL_DIR%\libwebp_x64.dll" >nul
if errorlevel 1 goto copyFailed
if exist "%SOURCE_DIR%libwebp_x86.dll" copy /Y "%SOURCE_DIR%libwebp_x86.dll" "%INSTALL_DIR%\libwebp_x86.dll" >nul
if errorlevel 1 goto copyFailed
if exist "%SOURCE_DIR%uninstall.bat" copy /Y "%SOURCE_DIR%uninstall.bat" "%INSTALL_DIR%\uninstall.bat" >nul
if errorlevel 1 goto copyFailed
if exist "%SOURCE_DIR%restart_explorer.bat" copy /Y "%SOURCE_DIR%restart_explorer.bat" "%INSTALL_DIR%\restart_explorer.bat" >nul
if errorlevel 1 goto copyFailed

set "LOCALE_COPY_ERR=0"
for /d %%L in ("%SOURCE_DIR%??-??") do call :copyLocale "%%~fL" "%%~nxL"
if "%LOCALE_COPY_ERR%"=="1" goto copyFailed

:registerDll
echo Registering "%INSTALL_DIR%\ApkShellext2.dll"...
"%REGASM%" /codebase "%INSTALL_DIR%\ApkShellext2.dll"
if errorlevel 1 goto regFailed

if "%NEED_RESTART_EXPLORER%"=="0" (
    echo Restarting Explorer so changes take effect immediately...
    taskkill /F /IM explorer.exe >nul 2>&1
    taskkill /F /IM dllhost.exe >nul 2>&1
    set "NEED_RESTART_EXPLORER=1"
    timeout /t 1 /nobreak >nul
)
call :ensureExplorer

ECHO.
ECHO Done! ApkShellext2 was installed to:
ECHO   %INSTALL_DIR%
ECHO You can now safely move or delete this installer folder.
ECHO.
ECHO /-------------------------------------------------------------------\
ECHO  apkshellext is an open-source project,
ECHO  Please visit http://www.apkshellext.com for more information
ECHO \-------------------------------------------------------------------/

popd
PAUSE
@ECHO ON
exit /b 0

:copyLocale
if not exist "%~1\ApkShellext2.resources.dll" goto :eof
if not exist "%INSTALL_DIR%\%~2" mkdir "%INSTALL_DIR%\%~2"
if errorlevel 1 set "LOCALE_COPY_ERR=1" & goto :eof
copy /Y "%~1\ApkShellext2.resources.dll" "%INSTALL_DIR%\%~2\ApkShellext2.resources.dll" >nul
if errorlevel 1 set "LOCALE_COPY_ERR=1"
goto :eof

:missingDll
echo ERROR: "%SOURCE_DIR%ApkShellext2.dll" was not found.
echo Installation failed.
pause
@ECHO ON
exit /b 1

:missingRegasm
echo ERROR: regasm.exe was not found at "%REGASM%".
echo Installation failed.
pause
@ECHO ON
exit /b 1

:copyFailed
ECHO.
ECHO ERROR: Failed to copy files to "%INSTALL_DIR%".
ECHO Installation failed.
if "%NEED_RESTART_EXPLORER%"=="1" call :ensureExplorer
popd
PAUSE
@ECHO ON
exit /b 1

:regFailed
ECHO.
ECHO ERROR: Failed to register "%INSTALL_DIR%\ApkShellext2.dll".
ECHO Installation failed.
if "%NEED_RESTART_EXPLORER%"=="1" call :ensureExplorer
popd
PAUSE
@ECHO ON
exit /b 1

:ensureExplorer
tasklist /FI "IMAGENAME eq explorer.exe" 2>nul | find /I "explorer.exe" >nul
if errorlevel 1 start "" "%WINDIR%\explorer.exe"
goto :eof
