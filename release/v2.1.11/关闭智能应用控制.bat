@echo off
chcp 65001 >nul
title 一键关闭 Windows 11 智能应用控制
setlocal
set "REGKEY=HKLM\SYSTEM\CurrentControlSet\Control\CI\Policy"
set "REGVAL=VerifiedAndReputablePolicyState"

fltmc >nul 2>&1
if errorlevel 1 (
  echo.
  echo  需要管理员权限，正在弹出授权窗口，请点“是”...
  powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
  exit /b
)

echo.
echo  ==================================================
echo   一键关闭 Windows 11「智能应用控制」（SAC）
echo  ==================================================
echo.

reg query "%REGKEY%" /v %REGVAL% >nul 2>&1
if errorlevel 1 goto NOSAC

reg query "%REGKEY%" /v %REGVAL% 2>nul | findstr /i "0x0" >nul
if not errorlevel 1 goto ALREADY

echo  当前状态：开启、拦截中
echo  正在关闭...
reg add "%REGKEY%" /v %REGVAL% /t REG_DWORD /d 0 /f >nul 2>&1
if errorlevel 1 goto FAIL

powershell -NoProfile -Command "Get-ChildItem -Path '%~dp0*.exe' -ErrorAction SilentlyContinue | Unblock-File" >nul 2>&1

echo.
echo  已关闭，重启电脑后生效。
echo  重启后再双击「桌面备忘录.exe」即可运行。
echo.
set /p "ans=现在立即重启？输入 Y 再回车立即重启，直接回车则稍后自己重启："
echo.
if /i "%ans%"=="Y" shutdown /r /t 8 /c "重启使设置生效"
if /i "%ans%"=="Y" echo  电脑将在几秒后重启...
goto END

:ALREADY
echo  这台电脑的「智能应用控制」本来就是关闭状态，无需处理。
echo  如果仍被拦截，请在弹窗点「正常」后，按《使用说明》里的手动步骤检查。
goto END

:NOSAC
echo  这台电脑没有开启「智能应用控制」（多半是 Windows 10），无需处理。
goto END

:FAIL
echo.
echo  自动修改失败：系统拒绝了写入（可能被安全策略或单位管控保护）。
echo  请按《使用说明》手动操作：Windows 安全中心 - 应用和浏览器控制 - 智能应用控制设置 - 关闭。
goto END

:END
echo.
pause
endlocal
