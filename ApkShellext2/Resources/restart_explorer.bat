@ECHO OFF
TASKKILL /F /IM explorer.exe
TASKKILL /F /IM dllhost.exe
START "" "%WINDIR%\explorer.exe"
