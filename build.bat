@echo off
rem ArtCore Notepad: build the program and the installer on Windows.
rem Needs the .NET SDK 8 and Inno Setup 6.
setlocal
cd /d "%~dp0"
dotnet run -c Release --project tests\Core.Tests || goto :error
dotnet build src\Notepad\ArtCoreNotepad.csproj -c Release -o dist\ArtCoreNotepad || goto :error
start "" /wait dist\ArtCoreNotepad\ArtCoreNotepad.exe --selftest
if errorlevel 1 (
  type "%TEMP%\artcore_notepad_selftest.txt"
  goto :error
)
set ISCC="%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if not exist %ISCC% set ISCC="%ProgramFiles%\Inno Setup 6\ISCC.exe"
%ISCC% setup.iss || goto :error
echo.
echo Done: installer\
exit /b 0

:error
echo Build failed.
exit /b 1
