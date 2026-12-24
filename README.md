# Todo API - Deployment Guide

## Deploy locally in MacOS Aug22 2026

```
source ~/.zshrc


which dotnet && dotnet --version

/Users/nenewang/.dotnet9/dotnet
9.0.317

# The database is only reachable from the server. Open a tunnel first, in another terminal:
#   ssh -L 5432:127.0.0.1:5432 root@69.62.89.251
ConnectionStrings__DefaultConnection="Host=localhost;Port=5432;Database=apinet;Username=apinet;Password=<ask: POSTGRES_PASSWORD on the server>" dotnet watch run --urls "http://localhost:5292"
```

## Deploy locally on Windows

### Removing 8080

```
netstat -ano | findstr ":8080"
Stop-Process -Id <PID> -Force
```

Alternatively

```
$env:SERVER_PORT = "8081"
make run
```

http://localhost:8080/swagger-ui/index.html#/

### One-time setup

**1. Install the .NET SDK.** `global.json` pins `9.0.317`, and SDK roll-forward only
moves *forward* — an older 9.0.x (e.g. 9.0.302) will not satisfy the pin and every
`dotnet` command fails with "A compatible .NET SDK was not found".

```powershell
winget install --id Microsoft.DotNet.SDK.9 --exact
dotnet --version   # must report 9.0.317 or higher
```

If `dotnet` isn't found in a fresh shell, add `C:\Program Files\dotnet` to PATH.

**2. Install the EF Core CLI** (needed for `make migrate`; not needed to just run the app):

```powershell
dotnet tool install --global dotnet-ef
```

**3. Set the connection string.** Use user-secrets rather than `appsettings.json` —
both `appsettings.json` and `appsettings.Development.json` are tracked by git, so a
password put there gets committed. User-secrets live outside the repo in
`%APPDATA%\Microsoft\UserSecrets\` and load automatically in Development.

```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=apinet;Username=apinet;Password=<ask: POSTGRES_PASSWORD on the server>"
```

For a local database instead, point it at your own Postgres — the code default is
`Host=localhost;Port=5432;Database=apinet;Username=apinet;Password=apinet`.

### Build and run

```powershell
dotnet restore
dotnet build
dotnet run --urls "http://localhost:5292"

# or with hot reload
dotnet watch run --urls "http://localhost:5292"
```

Then open:
- Swagger UI — http://localhost:5292/
- Health check — http://localhost:5292/health
- SignalR game hub — http://localhost:5292/game-hub

Migrations are applied automatically at startup (`Program.cs`), so the database is
brought up to date on every run.

Dev login seeded in Development: `developer@solo.local` / `Developer123!`
(configurable via the `DevAccount` section of `appsettings.json`).

### Run the tests

```powershell
dotnet test
```

### Notes / gotchas

- **"Build failed" from `dotnet build` or `make migrate`** usually means the app is
  still running and holding a lock on `bin\Debug\net9.0\TodoApi.dll`. Stop it first.
- **`make` on Windows** needs GnuWin32/Chocolatey make plus a bash on PATH — run the
  targets from Git Bash, not PowerShell.
- Overriding config from PowerShell uses `$env:` rather than the inline `VAR=value`
  prefix that works in bash:
  ```powershell
  $env:ConnectionStrings__DefaultConnection = "Host=...;Port=5432;..."
  $env:ASPNETCORE_ENVIRONMENT = "Development"
  ```

## Database migrations

Migrations run automatically when the app starts. To apply them on their own —
for example after pulling new code, without starting the app:

```bash
make migrate
```

This is idempotent: it applies only pending migrations and no-ops when the database
is already current. It also skips cleanly (exit 0) on hosts without the .NET SDK or
`dotnet-ef` installed, since the app migrates itself on startup there.

`make pull-all` runs this automatically after pulling. A migration failure there is
a warning rather than a hard error, so an unreachable database never breaks a pull.

```bash
# target a specific database instead of the app's configured one
make migrate CONNECTION_STRING="Host=...;Port=5432;Database=apinet;Username=apinet;Password=..."

# run against a non-Development environment
make migrate MIGRATE_ENV=Production
```

## Deploying to CapRover

### Method 1: Deploy from Docker Image (Recommended)

#### Step 1: Build and Push to Docker Registry

```bash
# Build the Docker image
docker build -t yourusername/todo-api:latest .
nelsonwang08

docker build -t nelsonwang08/todo-api:latest .
# Login to Docker Hub (or your registry)
docker login

# Push the image
docker push yourusername/todo-api:latest
docker push nelsonwang08/todo-api:latest
```

#### Step 2: Deploy on CapRover

1. Login to your CapRover dashboard
2. Go to **Apps** and click **One-Click Apps/Databases**
3. Create a new app (e.g., `todo-api`)
4. In the app settings:
   - Go to **Deployment** tab
   - Select **Method 3: Deploy from Image Registry**
   - Enter your image name: `yourusername/todo-api:latest`
   - Click **Deploy Now**

```
nelsonwang08/todo-api:latest
```

5. Configure Environment Variables:
   - Go to **App Configs** tab
   - Add environment variable:
     - `ASPNETCORE_ENVIRONMENT` = `Production`
   - Port mapping is automatic (CapRover will map to port 8080)

6. Enable HTTPS:
   - Go to **HTTP Settings**
   - Enable **HTTPS** and force redirect if needed

### Method 2: Deploy using Captain Definition File

#### Step 1: Create captain-definition file

Create `captain-definition` file in your project root:

```json
{
  "schemaVersion": 2,
  "dockerfilePath": "./Dockerfile"
}
```

#### Step 2: Deploy via CLI

```bash
# Install CapRover CLI
npm install -g caprover

# Login to CapRover
caprover login

# Deploy the app
caprover deploy
```

```
nelsonwang08/todo-api:latest .
```

Follow the prompts:
- Enter your CapRover server URL
- Enter your app name (e.g., `todo-api`)
- Confirm deployment

### Method 3: Deploy from GitHub/GitLab

1. Push your code to GitHub/GitLab
2. In CapRover dashboard:
   - Go to your app
   - Go to **Deployment** tab
   - Select **Method 5: Deploy from Github/Bitbucket/Gitlab**
   - Connect your repository
   - Set branch to deploy (e.g., `main`)
   - Click **Save & Update**

### Database Configuration

The app is configured to connect to your PostgreSQL database at:
```
Host: 143.198.247.248
Port: 5432
Database: postgres
Username: postgres
Password: 423825f574901021
```

⚠️ **Security Note**: For production, it's recommended to:
1. Use environment variables for database credentials
2. Store credentials in CapRover's **App Configs**
3. Update `Program.cs` to read from environment variables

#### Update Program.cs for Production (Optional):

```csharp
var connectionString = Environment.GetEnvironmentVariable("CONNECTION_STRING")
    ?? "Host=143.198.247.248;Port=5432;Database=postgres;Username=postgres;Password=423825f574901021";
```

Then in CapRover, add environment variable:
- `CONNECTION_STRING` = `Host=143.198.247.248;Port=5432;Database=postgres;Username=postgres;Password=423825f574901021`

## Accessing Your API

After deployment, your API will be available at:
- `https://todo-api.your-caprover-domain.com`
- Swagger UI: `https://todo-api.your-caprover-domain.com`

## API Endpoints

- `GET /api/todo` - Get all todos
- `GET /api/todo/{id}` - Get todo by id
- `POST /api/todo` - Create new todo
- `PUT /api/todo/{id}` - Update todo
- `DELETE /api/todo/{id}` - Delete todo

### JSON document store (`/api/store`)

Schemaless store for quick prototypes, same routes and response shape as
springbackend's `/api/store`. **Public, no auth**: don't store private data.
Documents live in the `store_documents` table (`jsonb`).

- `GET /api/store` - List collection names
- `GET /api/store/{collection}` - List documents (oldest first)
- `POST /api/store/{collection}` - Create from any JSON object → `201`
- `GET /api/store/{collection}/{id}` - Get one → `200` / `404`
- `PUT /api/store/{collection}/{id}` - Replace the whole body
- `PATCH /api/store/{collection}/{id}` - Merge top-level keys
- `DELETE /api/store/{collection}/{id}` - Delete one → `204`
- `DELETE /api/store/{collection}` - Delete the collection → `204`

Collection names: 1–100 letters (any language), digits, `_` or `-`.
Responses add `_id`, `_createdAt`, `_updatedAt`; those keys are ignored in
request bodies.

```bash
curl -X POST localhost:5292/api/store/notes -H 'Content-Type: application/json' -d '{"title":"hi"}'
curl localhost:5292/api/store/notes
```

### Content packs (`/api/content`)

Downloadable packs for the IRL Quest app: music, room GIFs and card art the
app doesn't bundle. They live in their own git repo, `irl_quest_content`;
the server keeps a clone, and apinet serves it read-only. The app reads
`GET /api/content/manifest.json` (its default source), then downloads each
file and checks its SHA-256.

- `GET /api/content/manifest.json` - The repo's committed manifest (every pack, file sizes and hashes)
- `GET /api/content/packs/{path}` - One pack file, with range requests

Only files listed in the manifest are served; `.git/`, `tools/` and anything
unlisted return `404`. Everything listed is **public**, so only push content
you have the right to distribute.

**Publishing:** in `irl_quest_content`, change a pack, bump its `version`,
run `python tools/build_manifest.py`, commit and push. Then run `make
deploy-main` on the server: it pulls `CONTENT_DIR` (`git pull --ff-only`), and
the packs are live at once. Every Jenkins deploy of apinet pulls it too. A push
to the content repo alone does not start a deploy. Give a replaced file a new
name: files are cached for a day.

**Server setup (once):**

1. Give the server read access to the private repo: add its SSH public key
   as a read-only *deploy key* in the repo's GitHub settings.
2. `make clone-all` clones it to `CONTENT_DIR` (default: next to apinet,
   `../irl_quest_content`; override with `CONTENT_DIR=` / `CONTENT_REPO=`).
3. Mount it into the container in `/root/docker/sites/apinet`'s compose file:

   ```yaml
       environment:
         - Content__Root=/data/content
       volumes:
         - /path/to/irl_quest_content:/data/content:ro
   ```

Locally, `Content:Root` defaults to `./content_data` (gitignored). Point it
at your checkout instead, e.g. `Content__Root=../solo_level_system/irl_quest_content
dotnet run`, or `CONTENT_DIR=... docker compose up`.

## Local Development

### Run Locally
```bash
dotnet run
```

Access at: `http://localhost:5000`

### Run with Docker
```bash
docker-compose up --build
```

Access at: `http://localhost:8080`

## Troubleshooting

### App won't start on CapRover
- Check logs in CapRover dashboard
- Verify port 8080 is exposed in Dockerfile
- Ensure `ASPNETCORE_URLS=http://+:8080` is set

### Database connection fails
- Verify database host is accessible from CapRover server
- Check firewall rules allow connection to PostgreSQL
- Test connection from CapRover server terminal

### Build fails
- Check Docker build logs
- Ensure all NuGet packages are restored
- Verify .NET 9.0 SDK is available in build image
