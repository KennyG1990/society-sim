@echo off
setlocal
set "runtime=dotnet"
if exist "%~dp0dotnet.path" set /p "runtime="<"%~dp0dotnet.path"
if defined SOCIETYSIM_DOTNET set "runtime=%SOCIETYSIM_DOTNET%"
if exist "%~dp0SocietySim.Cli.dll" goto packaged
if exist "%~dp0artifacts\operator\SocietySim.Cli.dll" goto installed
"%runtime%" run --project "%~dp0src\SocietySim.Cli" -c Release -- serve %*
goto finish
:installed
call "%~dp0artifacts\operator\Run Society Sim.cmd" %*
goto finish
:packaged
"%runtime%" "%~dp0SocietySim.Cli.dll" serve %*
:finish
if not errorlevel 1 exit /b 0
echo Society Sim could not start or save. See the message above.
if not defined SOCIETYSIM_UNATTENDED pause
exit /b 1
