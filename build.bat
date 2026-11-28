@echo off
REM Builds a single-file FPSGlitche.exe (self-contained: no .NET install needed to run it)
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
echo.
echo Done. Your program is in the "dist" folder: dist\FPSGLITCHE.exe
pause
