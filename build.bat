@echo off
rem Builds Cadence.exe with the .NET Framework 4 compiler that ships with Windows.
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set SPEECH=%WINDIR%\Microsoft.NET\assembly\GAC_MSIL\System.Speech\v4.0_4.0.0.0__31bf3856ad364e35\System.Speech.dll
set REFS="/r:%SPEECH%" /r:System.Windows.Forms.dll /r:System.Drawing.dll

if not exist app.ico (
  "%CSC%" /nologo /target:winexe /out:Cadence.exe %REFS% Cadence.cs || goto fail
  "%~dp0Cadence.exe" --make-icon "%~dp0app.ico" || goto fail
)
"%CSC%" /nologo /target:winexe /optimize+ /win32icon:app.ico /out:Cadence.exe %REFS% Cadence.cs || goto fail
echo Built Cadence.exe
exit /b 0
:fail
echo BUILD FAILED
exit /b 1
