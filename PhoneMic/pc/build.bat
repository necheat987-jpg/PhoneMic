@echo off
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:winexe /out:PhoneMic.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll PhoneMic.cs
set RESULT=%errorlevel%
if not defined CI pause
exit /b %RESULT%
