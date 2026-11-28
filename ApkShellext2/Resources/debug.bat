@ECHO OFF
ECHO #######################################################
ECHO ##            APK Shell Extension  2                 ##
ECHO ##                                                   ##
ECHO ##           http://www.apkshellext.com              ##
ECHO #######################################################

REM === Check for administrator privileges ===
net session >nul 2>&1
if %errorlevel% neq 0 (
    if "%~1"=="1" (
        echo Cannot elevate administrator privilege.
        echo Please try again with "Run as Administrator".
        echo Installation failed.
        pause
        exit /b 1
    )
    echo Requesting administrative privileges...
    set "SCRIPT_PATH=%~f0"
    powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath $env:SCRIPT_PATH -ArgumentList '1' -Verb RunAs"
    exit /b
)

pushd "%~dp0"

set "FRAMEWORK=%windir%\Microsoft.NET\Framework"
if /i "%PROCESSOR_ARCHITECTURE%"=="AMD64" set "FRAMEWORK=%windir%\Microsoft.NET\Framework64"
if /i "%PROCESSOR_ARCHITEW6432%"=="AMD64" set "FRAMEWORK=%windir%\Microsoft.NET\Framework64"
if /i "%PROCESSOR_ARCHITECTURE%"=="ARM64" set "FRAMEWORK=%windir%\Microsoft.NET\Framework64"
if /i "%PROCESSOR_ARCHITEW6432%"=="ARM64" set "FRAMEWORK=%windir%\Microsoft.NET\Framework64"
set "DOTNETVERSION=v4.0.30319"
set "REGASM=%FRAMEWORK%\%DOTNETVERSION%\regasm.exe"

"%REGASM%" /codebase "%~dp0apkshellext2.dll"

ECHO Done!
ECHO.
ECHO /-------------------------------------------------------------------\
ECHO  apkshellext is an open-source project,
ECHO  Please visit http://www.apkshellext.com for more information
ECHO \-------------------------------------------------------------------/

TASKKILL /F /IM explorer.exe
TASKKILL /F /IM dllhost.exe
START "" "%WINDIR%\explorer.exe"

popd
@ECHO ON
