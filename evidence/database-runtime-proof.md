# Database Runtime Proof

Date: 10 June 2026

This project now includes manual proof from the submission machine for the live desktop runtime and the Docker-backed SQL Server flow.

Files used as proof:

- `../test/docker_sqlserver_startup_checks.png` - terminal capture showing the app startup checks reporting:
  - Docker is running
  - SQL Server is running
  - the SQL Server Docker container is running
  - `ActivitiesDb` is accessible
- `../test/successfully_connected.png` - application screenshot showing the desktop app in a database connected state
- `../test/main_window_loaded_data.png` - live app window screenshot showing the runtime UI and database status area

What this proves:

- the Avalonia desktop app was launched on the submission machine
- Docker Desktop and the SQL Server container were running during the check
- the app could detect and connect to the available SQL Server database
