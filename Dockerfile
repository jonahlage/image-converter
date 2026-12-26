# ──────────────────────────────────────────────────────────────
# Image Converter API — Multi-stage Docker build
# ──────────────────────────────────────────────────────────────
# Stage 1: Build the .NET app
# Stage 2: Run it in a tiny runtime-only image
#
# WHY DOCKER?
# Docker packages your app + its exact .NET runtime + all
# dependencies into a single portable "container image."
# Railway (or any host) pulls that image and runs it — no need
# to install .NET on the server, no "works on my machine" issues.
# ──────────────────────────────────────────────────────────────

# ── Stage 1: Build ──────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy solution and project files first (cache NuGet restore).
# Directory.Build.props points the ImageSharp 3.2 license check at sixlabors.lic.
# Both files have to be in the build context before restore and the Release publish.
COPY ImageConverter.sln ./
COPY Directory.Build.props sixlabors.lic ./
COPY ImageConverter.API/ImageConverter.API.csproj ImageConverter.API/
COPY ImageConverter.Service/ImageConverter.Service.csproj ImageConverter.Service/
COPY ImageConverter.Model/ImageConverter.Model.csproj ImageConverter.Model/

# Restore the API project only. The solution also contains tests, which are
# not part of the published image. linux-x64 is restored with the publish RID
# so the assets file matches the runtime identifier below.
RUN dotnet restore ImageConverter.API/ImageConverter.API.csproj -r linux-x64

# Copy everything else and build.
# Magick.NET-Q8-x64 also contains Windows and linux-musl native libraries.
# Publishing for linux-x64 leaves only the glibc build used by this image.
COPY . .
RUN dotnet publish ImageConverter.API/ImageConverter.API.csproj \
    -c Release \
    -r linux-x64 \
    --self-contained false \
    -o /app/publish \
    --no-restore

# ── Stage 2: Runtime ────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# Copy published output from build stage
COPY --from=build /app/publish .

# Railway routes https://imageconverter.up.railway.app to port 8080 inside
# the container. PORT is the value the process binds to; the image defaults
# it to 8080 so a container started with no override still matches that route.
# Railway may inject PORT and that value wins. Local `dotnet run` does not
# set PORT and stays on http://localhost:5000.
ENV PORT=8080
EXPOSE 8080

# Official ASP.NET images include a non-root `app` user. Port 8080 is unprivileged.
USER app

# Start the API — Program.cs binds http://0.0.0.0:$PORT when PORT is set.
ENTRYPOINT ["dotnet", "ImageConverter.API.dll"]
