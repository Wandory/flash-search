@echo off
cd /d "%~dp0"
set "compiler=blood.exe"
"%compiler%" check || exit /b 1
"%compiler%" test || exit /b 1
"%compiler%" build --release --emit cdylib --emit-header flash.h -o FlashCore.dll || exit /b 1
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /unsafe /platform:x64 /optimize+ /r:System.Web.Extensions.dll /out:FlashMcp.exe Mcp.cs Catalog.cs Search.cs
