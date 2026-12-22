@echo off
chcp 65001 >nul
setlocal
title SOUL OPTIMIZER - 1-Click EXE Builder

echo ========================================================
echo   SOUL OPTIMIZER (Phase 1-9) - Build SoulOptimizer.exe
echo ========================================================
echo.

where dotnet >nul 2>&1
if %ERRORLEVEL% NEQ 0 (
    echo [!] ยังไม่พบ .NET 8 SDK บนเครื่องนี้
    echo     กำลังติดตั้ง Microsoft.DotNet.SDK.8 ผ่าน winget อัตโนมัติ...
    winget install Microsoft.DotNet.SDK.8 --accept-package-agreements --accept-source-agreements
    if %ERRORLEVEL% NEQ 0 (
        echo [X] ติดตั้งอัตโนมัติไม่สำเร็จ กรุณาดาวน์โหลด .NET 8.0 SDK x64 จาก https://dotnet.microsoft.com/download/dotnet/8.0
        pause
        exit /b 1
    )
    echo [i] ติดตั้งเสร็จแล้ว กรุณาปิดหน้าต่างนี้แล้วดับเบิลคลิก BUILD_EXE.bat อีกครั้ง
    pause
    exit /b 0
)

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\build-release.ps1" -Version "1.0.0" -CreateZip
if %ERRORLEVEL% NEQ 0 (
    echo.
    echo [X] การ Build ล้มเหลว กรุณาดูข้อความ Error ด้านบน
    pause
    exit /b 1
)

echo.
echo [OK] สร้างไฟล์ SoulOptimizer.exe เสร็จสมบูรณ์! กำลังเปิดโฟลเดอร์ปลายทาง...
explorer "%~dp0artifacts\release\v1.0.0-win-x64-self-contained\publish"
pause
