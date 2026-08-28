# Todo API - Deployment Guide

## Deploy locally in MacOS Aug22 2026

```
source ~/.zshrc


which dotnet && dotnet --version

/Users/nenewang/.dotnet9/dotnet
9.0.317

ConnectionStrings__DefaultConnection="Host=69.62.89.251;Port=5432;Database=apinet;Username=apinet;Password=apinet_s3cret_2026" dotnet watch run --urls "http://localhost:5292"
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
