# 1521 Call Survey – installation and operation

Internal web application for the 1521 user survey (telephone interviews, CATI).
Agents fill in the questionnaire in the browser and submit it; the form then clears for the next call.
Managers follow progress live, see results per question and export the data.

- **Stack:** ASP.NET Core 10 (Razor Pages) · SQL Server Express · IIS on Windows Server
- **Server specification:** separate document `1521_Call_Survey_Server_Specification.docx` (not in this repository)

## What the application does

| Page | Who | What |
|---|---|---|
| `/Interview` | Agents (and managers) | One click records a call without an interview (no answer, voicemail, wrong number, refused, interrupted). The questionnaire on one page. Skip rules applied live, required questions checked, Submit saves and clears the form. Screener S1 = "No" saves the call as *not eligible*. While questions are unanswered the button reads *Υποβολή ημιτελούς συνέντευξης* (orange); after a warning the interview is saved as *partial* (status 4) with the answers given. |
| `/Dashboard` | Managers | Completed vs the target, today vs the daily target, field day, calls and answered %, call outcomes, estimates (calls and agents needed per day, pace, projected finish date), per hour, per day, per agent. Refreshes every minute. |
| `/Settings` | Managers | Goals: target, field days, start date, working days (all / Mon–Sat / Mon–Fri), expected answered %, % of answered calls that become interviews, minutes per call type, calling hours per agent, available agents. Shows the estimates live while typing; saved goals are used by the Dashboard. |
| `/Results` | Managers | Frequency table for every question (completed interviews only). |
| `/Users` | Managers | Create agents and managers, reset passwords, disable accounts. |
| `/TrialData` | Managers | Delete the trial submissions before go-live: all calls up to and including a chosen day, after a preview and typing ΔΙΑΓΡΑΦΗ. Users and goals stay. Linked from the Στόχοι page. |
| `/export/report.csv` | Managers | Readable report: one row per interview (date, time, agent, status), one column per question, answers as text. |
| `/export/data.csv` | Managers | All interviews, one row each, with the questionnaire codes. |
| `/export/data.sav` | Managers | The same data as an SPSS file, ready to open: question texts as variable labels, answer codes with their value labels, SUBMITTED_AT as an SPSS date-time. |
| `/export/codebook.csv` | Managers | Variable names, questions, codes and labels. |

What is stored per interview: agent, submission date and time, status (1 = completed, 2 = not eligible, 4 = partial / interrupted) and the answers. The exports include partial interviews (status 4 with answers); the Results page counts completed interviews only.
No participant name or phone number is stored.

Data notes:
- Codes are exactly those of the questionnaire, including its different "ΔΓ/ΔΑ" codes (4, 6, 99, 5, 3 depending on the question).
- Variables: Greek section letters are exported as A, B, C (= Γ), D (= Δ), E, F. A2 is exported as A2_1 … A2_99 (1 = mentioned, 0 = not mentioned). D1 as D1_1 … D1_9. Γ4 "Άλλο" text as C4_OTH.
- Empty cell = question did not apply to this respondent (skip rule), or the interview was saved unfinished (STATUS = 4).
- The CSV uses `;` and UTF-8, so it opens directly in Excel with Greek settings.
- For SPSS use `data.sav` (*File → Open → Data*). It is UTF-8 (SPSS 16 or later). Variable labels are limited to 255 bytes by the SPSS format, so long question texts are shortened there; the full texts are in the codebook.

## 1. Server preparation (IT)

1. Windows Server 2022/2025 with **IIS** (Web Server role).
2. **ASP.NET Core 10 Hosting Bundle** – https://dotnet.microsoft.com/download/dotnet/10.0 → "Hosting Bundle". Restart IIS afterwards (`iisreset`).
3. **SQL Server Express** (default instance name `SQLEXPRESS`) and the `sqlcmd` tool.
4. Static IP, internal DNS name (e.g. `survey.company.local`), firewall rule for port 443/80 from the agent and manager network segments only.
5. *(Recommended)* a certificate from the internal CA for HTTPS.

## 2. Build the release package (developer PC)

```powershell
dotnet publish -c Release -o .\publish
```

Copy the `publish` folder to the server as `C:\Survey1521\app`, and the `scripts` folder as `C:\Survey1521\scripts`.

## 3. Database

The application creates its tables on first start. Create the empty database and give the IIS app pool access:

```sql
CREATE DATABASE Survey1521;
GO
USE Survey1521;
CREATE LOGIN [IIS APPPOOL\Survey1521] FROM WINDOWS;
CREATE USER  [IIS APPPOOL\Survey1521] FOR LOGIN [IIS APPPOOL\Survey1521];
ALTER ROLE db_owner ADD MEMBER [IIS APPPOOL\Survey1521];
```

Set the recovery model to SIMPLE (backups are full backups every 15 minutes, see section 6):

```sql
ALTER DATABASE Survey1521 SET RECOVERY SIMPLE;
```

## 4. Configuration

Edit `C:\Survey1521\app\appsettings.json`:

| Setting | Value |
|---|---|
| `ConnectionStrings:SurveyDb` | `Server=.\SQLEXPRESS;Database=Survey1521;Trusted_Connection=True;TrustServerCertificate=True;` |
| `Survey:TargetInterviews` | `28000` (initial goal; the manager changes goals on the Στόχοι page) |
| `Survey:FieldDays` | `15` working days (initial goal) |
| `Survey:AnswerRatePct`, `CompletionOfAnsweredPct`, `InterviewMinutes`, `AnsweredOtherMinutes`, `UnansweredMinutes`, `AgentHoursPerDay` | `30`, `60`, `8`, `2`, `1`, `6` (initial call assumptions; changed on the Στόχοι page) |
| `Survey:TimeZone` | `Europe/Athens` |
| `Seed:AdminPassword` | Password of the first manager account `admin`. Used only on the very first start. **Remove it from the file afterwards.** If left empty, a random password is written once to the application log. |
| `DataProtectionKeysPath` | Folder for the sign-in keys, e.g. `C:\Survey1521\keys` (empty = `App_Data\keys` inside the app folder). |

## 5. IIS site

1. **Application pool** `Survey1521`: .NET CLR version = *No Managed Code*, Start mode = *AlwaysRunning*, Idle time-out = `0`, regular recycling time = `0` (no restart during calling hours).
2. **Site** `Survey1521`: physical path `C:\Survey1521\app`, app pool `Survey1521`, binding for `survey.company.local` (HTTPS with the internal certificate, or HTTP 80).
3. Folder permissions for `IIS APPPOOL\Survey1521`: *Modify* on `C:\Survey1521\keys` (or `C:\Survey1521\app\App_Data`); *Read* on `C:\Survey1521\app`.
4. Browse to the site, sign in as `admin`, change nothing else yet.
5. **Users page:** reset the `admin` password, create the manager accounts and the agent accounts (e.g. `agent01` … `agent90`).

To see startup errors, set `stdoutLogEnabled="true"` in `web.config` and create the `logs` folder; turn it off again afterwards.

## 6. Backup (every 15 minutes)

`scripts\backup-db.ps1` takes a verified full backup and copies it to separate storage; files older than 14 days are deleted.

1. Create `D:\SurveyBackup` and give the SQL Server service account (`NT SERVICE\MSSQL$SQLEXPRESS`) *Modify* on it.
2. Task Scheduler → *Create Task*:
   - Run as a service account with access to the network share; *Run whether user is logged on or not*.
   - Trigger: daily, repeat every **15 minutes** for 1 day.
   - Action: `powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\Survey1521\scripts\backup-db.ps1 -Instance ".\SQLEXPRESS" -Database Survey1521 -LocalDir "D:\SurveyBackup" -CopyTo "\\backupserver\survey1521" -KeepDays 14`
3. Check `D:\SurveyBackup\backup.log` the next day.
4. **Before go-live:** restore one backup to a test database to prove it works.

## 7. Before go-live checklist

- [ ] Test interviews from 2–3 agent PCs, including the "not eligible" path and every skip rule (A4→A5, B1→B2, Γ1→Γ2/Γ3/Γ4, Δ4→Δ5).
- [ ] Manager checks the dashboard and opens the CSV export in Excel.
- [ ] Take a backup, then delete the test data on the Στόχοι page → *Διαγραφή δοκιμαστικών δεδομένων* (users and goals stay). If the Start date on the Στόχοι page was set for the trial, clear or correct it.
- [ ] Backup task runs and a restore has been tested.
- [ ] `Seed:AdminPassword` removed from `appsettings.json`.
- [ ] VM snapshot taken.

## 8. Updating to a new version

The new package has the same layout: `Survey1521\app`, `Survey1521\scripts`, `README.md`. Unzip it to a temporary folder, e.g. `C:\Temp\Survey1521`. Do it outside calling hours if possible: the site is offline for about a minute.

1. **Back up** the database and the current app folder:
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File C:\Survey1521\scripts\backup-db.ps1 -Instance ".\SQLEXPRESS" -Database Survey1521 -LocalDir "D:\SurveyBackup"
   robocopy C:\Survey1521\app "C:\Survey1521\app_backup_$(Get-Date -Format yyyyMMdd)" /E
   ```
2. **Take the site offline:** copy any small HTML file into `C:\Survey1521\app` as `app_offline.htm` (or stop the `Survey1521` site in IIS Manager). IIS then releases the application files. An agent who submits during this time sees "Δεν αποθηκεύτηκε… Δοκιμάστε ξανά" and the answers stay in the form.
3. **Copy the new files over the old ones**, keeping your own `appsettings.json`:
   ```powershell
   robocopy C:\Temp\Survey1521\app C:\Survey1521\app /E /XF appsettings.json app_offline.htm
   robocopy C:\Temp\Survey1521\scripts C:\Survey1521\scripts /E
   ```
   - robocopy exit codes below 8 mean success.
   - Do **not** delete the app folder first and do not use `/MIR`: `App_Data` (sign-in keys) and `logs` are not in the package and must stay.
   - Do **not** copy the package's `appsettings.json`: it has the original settings and the first admin password, not your connection string and goals.
4. **Bring the site back:** delete `C:\Survey1521\app\app_offline.htm` (or start the site again).
5. **Check:** the site opens, a manager can sign in, the Dashboard shows the existing interviews.

The application adds any new tables or columns itself at startup; the backup from step 1 is the way back. To roll back the files, copy `app_backup_<date>` back the same way.

## Continuous integration and deployment

- **CI:** `.github/workflows/ci.yml` builds the app on GitHub for every push to `main` and every pull request.
- **CD (pull-based, on the server):** `deploy/Deploy-Survey1521.ps1` runs every 5 minutes from the scheduled task *Survey1521 deploy*. When `main` has a new commit whose CI passed, it builds it, takes the site offline for a few seconds (`app_offline.htm`), copies the new files, keeps `App_Data`, `logs` and `appsettings.Production.json`, checks that `/Login` answers, and restores the previous files if it does not. Nothing on the internet connects to the server; the server only reads the repository.
- Install the task once, as the Windows user that deploys (no administrator rights needed if that user can write to the site folder): `powershell -NoProfile -ExecutionPolicy Bypass -File deploy\Install-DeployTask.ps1`. It runs while that user is signed in. Remove it with `-Remove`.
- Log, last deployed commit and the last 5 backups: `%LOCALAPPDATA%\Survey1521-deploy`. Redeploy by hand with `deploy\Deploy-Survey1521.ps1 -Force`.
- An agent who submits during the few seconds offline sees "Δεν αποθηκεύτηκε… Δοκιμάστε ξανά" and the answers stay in the form; pressing Submit again saves them once.
- Database changes: the app creates missing tables at startup (see `InitializeDatabaseAsync`). Take a database backup before deploying a commit that changes tables.

## Development

```powershell
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --urls http://localhost:5181
```

Uses the database `Survey1521_Dev` on `.\SQLEXPRESS` and creates the manager `admin` / `admin1234` (development only; this file is not published).

The questionnaire is defined once in `Survey/Questionnaire.cs`. The form, the skip rules, the server checks, the results page and the exports are all generated from it. If the database tables change, drop and recreate the database before the field starts (the app creates the tables; there are no migrations).
