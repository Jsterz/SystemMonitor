@echo off
setlocal EnableExtensions
title GitHub Backup - SystemMonitor

rem ============================================================
rem  github-backup.bat - back up this repo to GitHub
rem
rem  Run it from inside the repo folder. Double-clicking works:
rem  the script first switches to its own folder.
rem
rem  Usage:
rem    github-backup.bat ["commit message"]
rem    github-backup.bat
rem    github-backup.bat "Fixed overlay flicker"
rem
rem  With no message a timestamped one is used, e.g. Backup 2026-12-14_21:30
rem
rem  Environment variables override CONFIG:
rem    GITHUB_REPO_URL      repository URL, e.g. https://github.com/me/repo.git
rem    GITHUB_BRANCH        branch for a brand-new repo, e.g. main
rem    GITHUB_BACKUP_BUNDLE 0 to skip the local bundle backup
rem    NO_PAUSE=1           do not pause at the end, for scripted runs
rem
rem  Behaviour:
rem    * Not a git repo yet - runs git init, adds the remote below
rem      or asks for the URL, then makes the first commit.
rem    * Stages everything that is not ignored, commits if there
rem      is anything new, and pushes the current branch to origin.
rem    * Also writes a local git bundle backup to
rem      ..\Backups\<folder>\backup-<timestamp>.bundle, which is a
rem      complete copy of the repo that can be cloned back at any
rem      time, even with no network. Set GITHUB_BACKUP_BUNDLE=0 to
rem      skip it.
rem ============================================================

rem ----- CONFIG: edit this one line to your GitHub repository -----
set "REPO_URL=https://github.com/Jsterz/SystemMonitor.git"
rem -----------------------------------------------------------------

set "BUNDLE_BACKUP=1"
if defined GITHUB_BACKUP_BUNDLE set "BUNDLE_BACKUP=%GITHUB_BACKUP_BUNDLE%"
if defined GITHUB_REPO_URL set "REPO_URL=%GITHUB_REPO_URL%"
set "INIT_BRANCH=main"
if defined GITHUB_BRANCH set "INIT_BRANCH=%GITHUB_BRANCH%"
set "MSG="
if not "%~1"=="" set "MSG=%~1"
set "SKIP_PUSH="
set "EXITCODE=0"
cd /d "%~dp0"

where git >nul 2>&1
if not errorlevel 1 goto git_ok
echo [ERROR] Git was not found on PATH.
echo Install Git for Windows from https://git-scm.com/download/win and retry.
set "EXITCODE=1"
goto finish

:git_ok
if exist ".git" goto existing_repo
goto init_repo

rem ------------------------------------------------------------
:init_repo
echo %REPO_URL% | findstr /C:"OWNER/REPOSITORY" >nul
if errorlevel 1 goto init_local
echo The REPO_URL at the top of this script is still the placeholder.
set /p "REPO_URL=Paste the GitHub repository URL and press Enter, or just press Enter for a local-only backup: "
if not "%REPO_URL%"=="" goto init_local
set "SKIP_PUSH=1"
echo No remote URL given - this backup will be local only.
goto init_local

:init_local
git init -q --initial-branch="%INIT_BRANCH%"
if errorlevel 1 git init -q
if exist ".git" goto repo_created
echo [ERROR] git init failed. See the git message above.
set "EXITCODE=1"
goto finish

:repo_created
if defined SKIP_PUSH goto ensure_ignore
git remote add origin "%REPO_URL%"
if errorlevel 1 goto command_failed
echo Initialised a new git repo with origin = %REPO_URL%
goto ensure_ignore

rem ------------------------------------------------------------
:existing_repo
git remote get-url origin >nul 2>&1
if not errorlevel 1 goto ensure_ignore
echo Warning: this repo has no 'origin' remote, so nothing can be pushed to GitHub.
echo %REPO_URL% | findstr /C:"OWNER/REPOSITORY" >nul
if errorlevel 1 goto add_origin_from_config
set /p "REPO_URL=Paste the GitHub repository URL and press Enter, or just press Enter for a local-only backup: "
if not "%REPO_URL%"=="" goto add_origin_from_config
set "SKIP_PUSH=1"
echo Continuing with a local-only backup.
goto ensure_ignore

:add_origin_from_config
git remote add origin "%REPO_URL%"
if errorlevel 1 goto command_failed
echo Added origin = %REPO_URL%

rem ------------------------------------------------------------
:ensure_ignore
if exist ".gitignore" goto ignore_ok
echo No .gitignore found - creating a basic one so bin\, obj\ and .vs\ are not committed.
> .gitignore echo .vs/
>>.gitignore echo bin/
>>.gitignore echo obj/
>>.gitignore echo *.user
>>.gitignore echo SystemMonitor.json
>>.gitignore echo *.bundle
>>.gitignore echo Backups/

:ignore_ok
for /f "delims=" %%B in ('git branch --show-current') do set "BRANCH=%%B"
if not "%BRANCH%"=="" goto branch_ok
echo [ERROR] HEAD is detached, so there is no branch to back up.
echo Switch to a branch first, for example: git checkout main
set "EXITCODE=1"
goto finish

:branch_ok
echo Backing up branch '%BRANCH%'...
git status --short
git add -A
if errorlevel 1 goto command_failed
git diff --cached --quiet
if not errorlevel 1 goto nothing_staged
if not "%MSG%"=="" goto have_msg
for /f "delims=" %%T in ('powershell -NoProfile -Command "Get-Date -Format yyyy-MM-dd_HH:mm" 2^>nul') do set "TS=%%T"
if defined TS set "MSG=Backup %TS%"
if defined MSG goto have_msg
set "MSG=Backup"

:have_msg
git commit -m "%MSG%"
if errorlevel 1 goto command_failed
goto after_commit

:nothing_staged
echo Nothing new to commit - the working tree is unchanged.

:after_commit
if "%BUNDLE_BACKUP%"=="0" goto bundle_done
set "REPO_PATH=%~dp0"
if "%REPO_PATH:~-1%"=="\" set "REPO_PATH=%REPO_PATH:~0,-1%"
for %%I in ("%REPO_PATH%") do set "REPO_NAME=%%~nxI"
set "BUNDLE_DIR=%REPO_PATH%\..\Backups\%REPO_NAME%"
if exist "%BUNDLE_DIR%" goto bundle_dir_ok
mkdir "%BUNDLE_DIR%"
if errorlevel 1 goto command_failed

:bundle_dir_ok
for /f "delims=" %%T in ('powershell -NoProfile -Command "Get-Date -Format yyyyMMdd-HHmmss" 2^>nul') do set "BTS=%%T"
if not defined BTS set "BTS=backup"
git bundle create "%BUNDLE_DIR%\backup-%BTS%.bundle" --all
if errorlevel 1 goto bundle_failed
echo Local bundle backup created in %BUNDLE_DIR%
goto bundle_done

:bundle_failed
echo Warning: the local bundle backup failed - continuing with the push to GitHub.

:bundle_done
if defined SKIP_PUSH goto push_skipped
echo Pushing '%BRANCH%' to origin...
git push -u origin "%BRANCH%"
if not errorlevel 1 goto push_ok
echo [ERROR] Push failed. Your commits are saved locally and in the bundle above.
echo Common causes: not signed in to GitHub over HTTPS, a missing SSH key,
echo or origin has newer commits, in which case pull or rebase manually first.
set "EXITCODE=1"
goto finish

:push_ok
echo Backup complete - '%BRANCH%' pushed to GitHub.
goto summary

:push_skipped
echo Backup complete - saved locally only, as no remote is configured.

:summary
git status -sb
git log -1 --oneline
goto finish

rem ------------------------------------------------------------
:command_failed
echo [ERROR] The git command above failed. See its message for details.
set "EXITCODE=1"
goto finish

:finish
echo.
if not defined NO_PAUSE pause
exit /b %EXITCODE%
