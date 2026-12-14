@echo off
setlocal EnableExtensions
title GitHub Checkout - SystemMonitor

rem ============================================================
rem  github-checkout.bat - restore or update this repo from GitHub
rem
rem  Run it from inside the repo folder. Double-clicking works:
rem  the script first switches to its own folder.
rem
rem  Usage:
rem    github-checkout.bat [branch] [repo-url]
rem    github-checkout.bat main
rem    github-checkout.bat feature-x https://github.com/me/repo.git
rem
rem  With no arguments it uses the CONFIG values below.
rem  Environment variables override CONFIG:
rem    GITHUB_REPO_URL   repository URL, e.g. https://github.com/me/repo.git
rem    GITHUB_BRANCH     branch to check out, e.g. main
rem    NO_PAUSE=1        do not pause at the end, for scripted runs
rem
rem  Behaviour:
rem    * Existing repo - fetch, switch branch, fast-forward pull.
rem      Refuses to run with uncommitted changes, so back up first
rem      with github-backup.bat.
rem    * Empty folder - checks the repo out into this folder.
rem    * Folder with files but no .git - initialises git here and
rem      checks the branch out, asking first because tracked files
rem      will be overwritten. Untracked files such as bin and obj
rem      are kept.
rem ============================================================

rem ----- CONFIG: edit this one line to your GitHub repository -----
set "REPO_URL=https://github.com/Jsterz/SystemMonitor.git"
set "BRANCH=main"
rem -----------------------------------------------------------------

if defined GITHUB_REPO_URL set "REPO_URL=%GITHUB_REPO_URL%"
if defined GITHUB_BRANCH set "BRANCH=%GITHUB_BRANCH%"
if not "%~1"=="" set "BRANCH=%~1"
if not "%~2"=="" set "REPO_URL=%~2"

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
goto fresh_folder

rem ------------------------------------------------------------
:existing_repo
git remote get-url origin >nul 2>&1
if not errorlevel 1 goto have_origin
echo No 'origin' remote is configured for this repo yet.
echo %REPO_URL% | findstr /C:"OWNER/REPOSITORY" >nul
if errorlevel 1 goto add_origin
echo The REPO_URL at the top of this script is still the placeholder.
set /p "REPO_URL=Paste the GitHub repository URL and press Enter: "
if not "%REPO_URL%"=="" goto add_origin
echo [ERROR] No repository URL given, so there is nothing to check out from.
echo Edit the REPO_URL line at the top of this script, set GITHUB_REPO_URL,
echo or pass it as the second argument.
set "EXITCODE=1"
goto finish

:add_origin
git remote add origin "%REPO_URL%"
if not errorlevel 1 goto have_origin
echo [ERROR] Could not add the origin remote. See the git message above.
set "EXITCODE=1"
goto finish

:have_origin
echo Fetching from origin...
git fetch origin
if not errorlevel 1 goto fetched
echo [ERROR] git fetch failed.
echo For a private repo over HTTPS, sign in when Git Credential Manager
echo prompts. For SSH, check that your key is loaded.
set "EXITCODE=1"
goto finish

:fetched
set "DIRTY="
for /f "delims=" %%L in ('git status --porcelain') do set "DIRTY=1"
if not defined DIRTY goto clean_tree
echo [ERROR] There are uncommitted or untracked changes, so checkout is refused.
echo Run github-backup.bat to save them first, or commit/stash them manually.
git status --short
set "EXITCODE=1"
goto finish

:clean_tree
git rev-parse --verify --quiet "refs/remotes/origin/%BRANCH%" >nul 2>&1
if not errorlevel 1 goto remote_branch_ok
echo [ERROR] Branch '%BRANCH%' does not exist on origin. Branches on origin:
git branch -r
set "EXITCODE=1"
goto finish

:remote_branch_ok
git show-ref --verify --quiet "refs/heads/%BRANCH%"
if errorlevel 1 goto create_local_branch
git checkout "%BRANCH%"
if errorlevel 1 goto command_failed
git pull --ff-only origin "%BRANCH%"
if errorlevel 1 goto command_failed
goto success

:create_local_branch
git checkout -b "%BRANCH%" "origin/%BRANCH%"
if errorlevel 1 goto command_failed
goto success

rem ------------------------------------------------------------
:fresh_folder
echo %REPO_URL% | findstr /C:"OWNER/REPOSITORY" >nul
if errorlevel 1 goto url_ok
echo The REPO_URL at the top of this script is still the placeholder.
set /p "REPO_URL=Paste the GitHub repository URL and press Enter: "
if not "%REPO_URL%"=="" goto url_ok
echo [ERROR] No repository URL given, so there is nothing to check out from.
echo Edit the REPO_URL line at the top of this script, set GITHUB_REPO_URL,
echo or pass it as the second argument.
set "EXITCODE=1"
goto finish

:url_ok
set "HASFILES="
for /f "delims=" %%F in ('dir /b /a-d') do if not "%%F"=="github-checkout.bat" if not "%%F"=="github-backup.bat" set "HASFILES=1"
for /d %%D in (*) do set "HASFILES=1"
if not defined HASFILES goto fresh_init
echo This folder already contains files but is not a git repo yet.
echo Tracked files from GitHub will be overwritten with the repo versions.
echo Untracked files such as bin\ and obj\ are kept.
set /p "CONFIRM=Continue and check out branch '%BRANCH%'? Type Y and press Enter: "
if /i "%CONFIRM%"=="Y" goto fresh_init
if /i "%CONFIRM%"=="YES" goto fresh_init
echo Cancelled - nothing was changed.
set "EXITCODE=2"
goto finish

:fresh_init
git init -q
if errorlevel 1 goto command_failed
git remote add origin "%REPO_URL%"
if errorlevel 1 goto command_failed
echo Fetching from origin...
git fetch origin
if not errorlevel 1 goto fresh_fetched
echo [ERROR] git fetch failed.
echo Check the URL is correct. For a private repo over HTTPS, sign in when
echo Git Credential Manager prompts. For SSH, check that your key is loaded.
set "EXITCODE=1"
goto finish

:fresh_fetched
git rev-parse --verify --quiet "refs/remotes/origin/%BRANCH%" >nul 2>&1
if not errorlevel 1 goto fresh_checkout
echo Branch '%BRANCH%' was not found on origin, so the repo default branch will be used.
git branch -r
for /f "tokens=1* delims=/" %%B in ('git symbolic-ref --short refs/remotes/origin/HEAD 2^>nul') do set "BRANCH=%%C"
git rev-parse --verify --quiet "refs/remotes/origin/%BRANCH%" >nul 2>&1
if not errorlevel 1 goto branch_resolved
git remote set-head origin --auto >nul 2>&1
for /f "tokens=1* delims=/" %%B in ('git symbolic-ref --short refs/remotes/origin/HEAD 2^>nul') do set "BRANCH=%%C"
git rev-parse --verify --quiet "refs/remotes/origin/%BRANCH%" >nul 2>&1
if not errorlevel 1 goto branch_resolved
git rev-parse --verify --quiet "refs/remotes/origin/main" >nul 2>&1
if errorlevel 1 goto try_master_branch
set "BRANCH=main"
goto branch_resolved

:try_master_branch
git rev-parse --verify --quiet "refs/remotes/origin/master" >nul 2>&1
if errorlevel 1 goto no_remote_branch
set "BRANCH=master"

:branch_resolved
echo Using branch '%BRANCH%' instead.

:fresh_checkout
git checkout -f -B "%BRANCH%" "origin/%BRANCH%"
if errorlevel 1 goto command_failed
goto success

:no_remote_branch
echo [ERROR] The remote has no readable default branch - nothing was checked out.
set "EXITCODE=1"
goto finish

rem ------------------------------------------------------------
:command_failed
echo [ERROR] The git command above failed. See its message for details.
set "EXITCODE=1"
goto finish

:success
echo.
echo Checkout complete - branch '%BRANCH%':
git status -sb
git log -1 --oneline

:finish
echo.
if not defined NO_PAUSE pause
exit /b %EXITCODE%
