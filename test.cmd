@echo off
setlocal
cd /d "%~dp0"
set "cs=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
"%cs%" /nologo /unsafe /optimize+ /platform:x64 /main:Bench /out:Bench.exe Bench.cs Catalog.cs Search.cs || exit /b 1
.\Bench.exe %*
