@echo off
title Colony Link chat
where node >nul 2>nul || (echo Node.js is needed: https://nodejs.org & pause & exit /b)
node "%~dp0helper\chat.js" "%~dp0colony notes.md"
pause
