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
echo Uninstallation failed.
pause
exit /b 1

:gotAdmin
set "SOURCE_DIR=%~dp0"
set "INSTALL_BASE=%ProgramFiles%"
if defined ProgramW6432 set "INSTALL_BASE=%ProgramW6432%"
set "INSTALL_DIR=%INSTALL_BASE%\ApkShellext2"

set "FRAMEWORK=%windir%\Microsoft.NET\Framework"
if /i "%PROCESSOR_ARCHITECTURE%"=="AMD64" set "FRAMEWORK=%windir%\Microsoft.NET\Framework64"
if /i "%PROCESSOR_ARCHITEW6432%"=="AMD64" set "FRAMEWORK=%windir%\Microsoft.NET\Framework64"
if /i "%PROCESSOR_ARCHITECTURE%"=="ARM64" set "FRAMEWORK=%windir%\Microsoft.NET\Framework64"
if /i "%PROCESSOR_ARCHITEW6432%"=="ARM64" set "FRAMEWORK=%windir%\Microsoft.NET\Framework64"
set "DOTNETVERSION=v4.0.30319"
set "REGASM=%FRAMEWORK%\%DOTNETVERSION%\regasm.exe"

echo Stopping Explorer to unlock shell extension files...
taskkill /F /IM explorer.exe >nul 2>&1
taskkill /F /IM dllhost.exe >nul 2>&1
timeout /t 1 /nobreak >nul

if exist "%INSTALL_DIR%\ApkShellext2.dll" call :unregisterDll "%INSTALL_DIR%\ApkShellext2.dll"

if /i not "%SOURCE_DIR%"=="%INSTALL_DIR%\" if exist "%SOURCE_DIR%ApkShellext2.dll" call :unregisterDll "%SOURCE_DIR%ApkShellext2.dll"

if not exist "%INSTALL_DIR%" goto restartExplorer

echo Removing installed files from "%INSTALL_DIR%"...
if exist "%INSTALL_DIR%\ApkShellext2.dll" del /f /q "%INSTALL_DIR%\ApkShellext2.dll" >nul 2>&1
if exist "%INSTALL_DIR%\ApkShellext2.dll.config" del /f /q "%INSTALL_DIR%\ApkShellext2.dll.config" >nul 2>&1
if exist "%INSTALL_DIR%\libwebp_x64.dll" del /f /q "%INSTALL_DIR%\libwebp_x64.dll" >nul 2>&1
if exist "%INSTALL_DIR%\libwebp_x86.dll" del /f /q "%INSTALL_DIR%\libwebp_x86.dll" >nul 2>&1
if exist "%INSTALL_DIR%\restart_explorer.bat" del /f /q "%INSTALL_DIR%\restart_explorer.bat" >nul 2>&1
for /d %%L in ("%INSTALL_DIR%\??-??") do call :removeLocale "%%~fL"

:restartExplorer
echo Restarting Explorer...
tasklist /FI "IMAGENAME eq explorer.exe" 2>nul | find /I "explorer.exe" >nul
if errorlevel 1 start "" "%WINDIR%\explorer.exe"

set "SELF_DELETE=0"
if /i "%SOURCE_DIR%"=="%INSTALL_DIR%\" set "SELF_DELETE=1"
if "%SELF_DELETE%"=="0" if exist "%INSTALL_DIR%" rmdir /s /q "%INSTALL_DIR%" >nul 2>&1

ECHO.
ECHO Done! ApkShellext2 has been uninstalled.
ECHO.
ECHO /-------------------------------------------------------------------\
ECHO  apkshellext is an open-source project,
ECHO  Please visit http://www.apkshellext.com for more information
ECHO \-------------------------------------------------------------------/

PAUSE
@ECHO ON

if not "%SELF_DELETE%"=="1" exit /b 0
cd /d "%SystemRoot%"
start "" /b cmd /c "timeout /t 2 /nobreak >nul & rmdir /s /q "%INSTALL_DIR%""
exit /b 0

:unregisterDll
echo Unregistering "%~1"...
"%REGASM%" /unregister "%~1"
goto :eof

:removeLocale
if exist "%~1\ApkShellext2.resources.dll" rmdir /s /q "%~1" >nul 2>&1
goto :eof
