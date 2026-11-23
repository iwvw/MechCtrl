@echo off
chcp 65001 >nul
title 键盘背光寄存器标定实验
"%~dp0bin\Debug\net10.0-windows10.0.26100.0\MechCtrl.EcProbe.Cli.exe" bllab
echo.
pause
