# Image Converter

A .NET 10 REST API and a TypeScript frontend that convert images between PNG, JPEG, WebP, GIF, BMP, TIFF, TGA, QOI, and AVIF, with optional resize, JPEG, WebP, and AVIF quality, a before/after size comparison, batch zip downloads, and a favicon pack. HEIC and HEIF photos, including iPhone uploads, can be used as input and converted to any of those output formats.

## Live demo

[https://jonahlage.github.io/image-converter/](https://jonahlage.github.io/image-converter/)

The GitHub Pages site is the frontend. `frontend/` is the source of truth. A GitHub Actions workflow builds that folder and publishes `index.html`, the favicons, and `dist/app.js`. When the page is opened on `github.io` it calls the Railway API at `https://imageconverter.up.railway.app` (`POST /image-converter/local/convert`). Serving the same frontend on localhost keeps using `http://localhost:5000/image-converter`.

The API allows the Pages origin `https://jonahlage.github.io`. Railway routes the public domain to port **8080** inside the container and checks `GET /health`.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [Node.js](https://nodejs.org/) 26 (the frontend)
- Docker, if you want to build the container image

## Run locally

### API

```bash
dotnet run --project ImageConverter.API
```

The API listens on **http://localhost:5000**. `dotnet run` reads `ImageConverter.API/Properties/launchSettings.json`, which sets that URL.

`PORT` is not set for local development. When `PORT` is set, the process binds `http://0.0.0.0:$PORT` instead. The Docker image sets `PORT=8080`, and Railway can override it.

```bash
curl -s http://localhost:5000/health
```

### Frontend

```bash
cd frontend
npm ci
npm run build
npx --yes serve -l 3000
```

Open **http://localhost:3000**. The page calls the API on port 5000. Drop images anywhere on the page, paste an image from the clipboard, or browse for files. The original and converted previews sit side by side and show pixel dimensions, byte size, and the percent change.

### Tests

```bash
dotnet test -c Release
```

### Release publish

```bash
dotnet publish ImageConverter.API/ImageConverter.API.csproj -c Release -r linux-x64 --self-contained false -o artifacts/api
```

That runtime identifier is what the Docker image uses. It publishes the linux-x64 Magick.NET native library and leaves the Windows and linux-musl builds out. `dotnet run` does not set a runtime identifier, so a local run uses the native library for the machine (win-x64 on Windows, linux-x64 on Linux) from the same `Magick.NET-Q8-x64` package.

### Docker

```bash
docker build -t image-converter .
docker run --rm -p 8080:8080 image-converter
```

Then `curl -s http://localhost:8080/health`. To use another port, pass it explicitly: `docker run --rm -e PORT=9090 -p 9090:9090 image-converter`.

## API

### `GET /health`

Returns `200` and `{ "status": "healthy" }`. Railway's health check uses this path (`railway.toml`).

### `POST /image-converter/local/convert`

Multipart form field `file`, plus query parameters:

| Query | Meaning | Default |
| --- | --- | --- |
| `outputFormat` | `Png` (0), `Jpeg` (1), `Webp` (2), `Bmp` (3), `Tiff` (4), `Gif` (5), `Tga` (6), `Qoi` (7), `Avif` (8) | `Png` |
| `favicon` | `true` returns a zip instead of one image: `favicon.ico` (16, 32, and 48), `apple-touch-icon.png` (180), `icon-192.png`, and `icon-512.png`. Resize is ignored. Not available on the batch endpoint. | `false` |
| `jpegQuality` | JPEG quality when `quality` is omitted, clamped to 1–100 | `90` |
| `quality` | JPEG, WebP, and AVIF quality, clamped to 1–100. Overrides `jpegQuality` for JPEG. The demo sends `85`. AVIF uses 85 when this is omitted and does not use `jpegQuality`. | omitted |
| `lossless` | WebP and AVIF. `true` writes a lossless WebP, or an AVIF at quality 100 with 4:4:4 chroma. Ignored for every other format. | `false` |
| `stripMetadata` | Remove EXIF (including GPS), IPTC, and XMP. The ICC color profile is kept. | `true` |
| `rotate` | Clockwise rotation applied after EXIF auto-orient. `0`, `90`, `180`, or `270`. | none |
| `flipHorizontal` | Flip left-right after rotation. | `false` |
| `flipVertical` | Flip top-bottom after the horizontal flip. | `false` |
| `cropX`, `cropY`, `cropWidth`, `cropHeight` | Crop rectangle in pixels after orient, rotate, and flip. All four are required together and must lie inside the image. | none |
| `resizeWidth` | Optional width in pixels, applied after the crop | none |
| `resizeHeight` | Optional height in pixels | none |

When `quality` and `lossless` are both omitted, JPEG still uses `jpegQuality` (default 90) and WebP still uses the previous encoder defaults. Passing `quality` forces a lossy WebP at that quality. `lossless=true` forces a lossless WebP. AVIF uses quality 85 when `quality` is omitted, including when `jpegQuality` is set. `lossless=true` for AVIF writes quality 100 with `heic:chroma=444`. The demo's quality slider starts at 85 and is shown for JPEG, WebP, and AVIF; the lossless checkbox is shown for WebP and AVIF.

AVIF is decoded and encoded with Magick.NET Q8. The upload is identified by an ISO BMFF `ftyp` brand of `avif`, `avis`, or `avio`. HEIC and HEIF uploads are identified by `heic`, `heix`, `hevc`, `hevx`, `mif1`, or `msf1` and decoded with the same Magick.NET / libheif bridge. HEIC and HEIF are input-only: they are not an `outputFormat`. The first frame is decoded, handed to ImageSharp, and then auto-orient, rotate, flip, crop, resize, and metadata stripping run as they do for every other format. Encoding uses `heic:speed=6`. One AVIF encode is allowed 60 seconds. If that elapses, that image fails with `AVIF encoding timed out.` A Magick decode that exceeds 60 seconds fails with `Image decoding timed out.` A batch lists the line in `errors.txt` and still returns the other files. Animated AVIF or HEIF keeps the first frame. 10-bit and 12-bit sources are flattened to 8 bits per channel.

When both resize dimensions are set, the image is fitted inside that box and the aspect ratio is kept. When only one is set, the other side follows the aspect ratio. Animated images are converted from the first frame.

`stripMetadata` defaults to `true` even when the parameter is omitted, which is a deliberate change from the previous decoder setting that skipped every metadata block. EXIF (including GPS), IPTC, and XMP are removed. An ICC profile on the source is copied to the output. `stripMetadata=false` keeps EXIF, IPTC, XMP, and ICC. The demo checkbox starts checked.

Every image is auto-oriented from its EXIF orientation before anything else, so crop coordinates match the upright picture. The order is auto-orient, then `rotate`, then `flipHorizontal`, then `flipVertical`, then the crop, then resize. `rotate` values other than 0, 90, 180, and 270 are rejected. A partial crop, or one that leaves the image, is rejected. The demo draws the same order on the original preview: drag a rectangle to set the crop.

Success returns the converted bytes with a `Content-Type` and a sanitized file name. The response also carries the size comparison:

| Header | Meaning |
| --- | --- |
| `X-Original-Bytes` | Uploaded file length |
| `X-Output-Bytes` | Encoded file length |
| `X-Size-Change-Percent` | `(output - original) / original × 100`, one decimal. Negative means smaller. |
| `X-Output-Width` | Encoded width in pixels |
| `X-Output-Height` | Encoded height in pixels |

CORS exposes those headers, `Content-Disposition`, and `Retry-After` so the browser demo can read them. Errors return `400` and `{ "error": "..." }`. A body over the upload limit can be rejected with `413` before the action runs. When the caller is over the per-IP limit, or every AVIF or batch slot is taken, the API returns `429` with `Retry-After` and `{ "error": "..." }`. Responses do not include exception text.

```bash
curl -sS -D - -o out.webp \
  -F "file=@photo.png" \
  "http://localhost:5000/image-converter/local/convert?outputFormat=Webp&quality=85&resizeWidth=800&resizeHeight=600"
```

### `POST /image-converter/local/convert/batch`

Same query parameters as the single-image endpoint. The multipart field is `files`, repeated once per image. Every file is converted with those settings. Independent conversions run in parallel, bounded by `ImageConversion:BatchParallelism` (default `Math.Clamp(Environment.ProcessorCount, 1, 4)`). AVIF encodes still wait for an `AvifConcurrency` slot, and the request still needs a batch slot. Converted files are then written to `application/zip` (`converted.zip`) in upload order.

A file that fails validation or decoding does not fail the batch. The zip contains the images that succeeded plus `errors.txt`, one line per failure (`file name: reason`). The line uses the same messages as the single-image endpoint and does not include exception text. If every file fails, the response is still `200` and the zip contains only `errors.txt`.

The whole request is rejected with `400` when there are no files, more than `MaxBatchFiles` files, or the summed upload size exceeds `MaxBatchBytes`. Each image still has to pass the single-image limits.

```bash
curl -sS -D - -o converted.zip \
  -F "files=@one.png" \
  -F "files=@two.jpg" \
  "http://localhost:5000/image-converter/local/convert/batch?outputFormat=Webp&quality=85"
```

## Limits

Defaults live in `appsettings.json` under `ImageConversion`. Override them with environment variables such as `ImageConversion__MaxUploadBytes`.

| Limit | Default |
| --- | --- |
| Max upload | 20 MiB (20971520 bytes) |
| Max source width or height | 8192 px |
| Max source pixels | 25,000,000 |
| Max resize width or height | 8192 px |
| Max resize pixels | 25,000,000 |
| Max files in one batch | 20 |
| Max total size of one batch | 100 MiB (104857600 bytes) |
| Batch conversion parallelism | `0` (use `Math.Clamp(Environment.ProcessorCount, 1, 4)`) |

The server also caps a single ImageSharp buffer allocation. These limits are aimed at decompression bombs and huge resize targets.

## Rate limiting and concurrency

Convert, batch, and favicon requests are limited per client IP. `GET /health` is exempt so Railway health checks are never throttled. Defaults live in `appsettings.json` under `RateLimiting`. Override them with environment variables such as `RateLimiting__PermitLimit`.

| Setting | Default | Meaning |
| --- | --- | --- |
| `PermitLimit` | 30 | Convert, batch, and favicon requests allowed per IP in one window |
| `WindowSeconds` | 60 | Fixed-window length |
| `QueueLimit` | 0 | Extra requests queued after the permit limit. `0` rejects immediately |
| `AvifConcurrency` | 2 | AVIF encodes that may run at once in the process |
| `BatchConcurrency` | 2 | Batch zip conversions that may run at once in the process |
| `BusyRetryAfterSeconds` | 2 | `Retry-After` value when a concurrency slot is unavailable |

A request over the per-IP window returns `429` and `Too many requests. Try again later.` A request that finds every AVIF or batch slot busy returns `429` and `The converter is busy. Try again shortly.` Both responses include `Retry-After`.

The API calls `UseForwardedHeaders` and trusts `X-Forwarded-For` from the immediate proxy so the limit keys off the real client IP behind Railway. If that header is missing, the limit uses `RemoteIpAddress`.

## Security headers

Every API response, including `GET /health`, conversion downloads, and errors, carries:

| Header | Value |
| --- | --- |
| `X-Content-Type-Options` | `nosniff` |
| `Referrer-Policy` | `no-referrer` |
| `X-Frame-Options` | `DENY` |
| `Permissions-Policy` | `accelerometer=(), camera=(), geolocation=(), gyroscope=(), magnetometer=(), microphone=(), payment=(), usb=()` |

The Pages frontend sets a Content-Security-Policy meta tag that allows its own script, inline styles, `blob:` and `data:` images, and connections to the Railway API plus the localhost development endpoints.

## CORS

Origins are an explicit list. `*` is ignored in every environment, including Development.

Always allowed:

- `https://jonahlage.github.io`

Also allowed when `ASPNETCORE_ENVIRONMENT` is `Development` (`dotnet run` sets this):

- `http://localhost:3000`
- `http://127.0.0.1:3000`
- `http://localhost:5000`
- `http://127.0.0.1:5000`

Add more with the `ALLOWED_ORIGINS` environment variable (comma-separated) or `Cors:AllowedOrigins` in configuration. Example: `ALLOWED_ORIGINS=https://photos.example`. The value must match the browser origin exactly, with no path and no trailing slash.

## ImageSharp

`SixLabors.ImageSharp` is **3.2.1**.

GIF, TGA, and QOI use that version's built-in encoders and decoders. ICO is not one of them: 3.2.1 has no `IcoEncoder` or `IcoDecoder`, so ICO is not an input or `outputFormat`. The favicon pack still includes `favicon.ico`, built here as a PNG-in-ICO container around images encoded with the built-in PNG encoder. `favicon=true` on a batch request is rejected.

ImageSharp 3.x uses the [Six Labors Split License](https://github.com/SixLabors/ImageSharp/blob/main/LICENSE). That license grants Apache 2.0 terms for open-source or source-available software, non-profits, and for-profit use under 1M USD annual gross revenue. Other direct use needs a commercial license.

From 3.2.0 on, a direct package reference fails `dotnet build -c Release` and `dotnet publish -c Release` unless a Six Labors license key is configured. This repository commits an assembly-scoped community license as `sixlabors.lic`. `Directory.Build.props` sets `SixLaborsLicenseFile` so `ImageConverter.Service` and `ImageConverter.Tests` both pick it up. The key names those two assemblies, is meant to be committed, and expires 2028-03-04 UTC.

3.2.1 includes the fixes for the six NuGet advisories reported against 3.1.12, including TIFF encode and decode issues this API can reach. Upload, pixel, and resize limits stay in place. ImageSharp 3.2.1 has no AVIF codec. AVIF stays on the Magick.NET bridge above so this project can keep the 3.2.1 community license.

## AVIF and Magick.NET

AVIF encode and decode, and HEIC/HEIF decode, use `Magick.NET-Q8-x64` 15.1.1 only. Every other format still goes through ImageSharp 3.2.1. HEIC and HEIF are not written.

Magick.NET is Apache-2.0. The native library is ImageMagick 7.1.2-36, under the [ImageMagick License](https://imagemagick.org/license/) (commercial use is allowed; redistribution needs attribution and a copy of the license). The package `Notice.txt` lists the bundled codecs, including aom 3.15.3 (BSD-2-Clause) and libheif / libde265 (LGPL). Those LGPL libraries are statically linked into `Magick.Native-Q8-x64.dll.so`. The linux-x64 publish layout keeps that `.so` as its own file so it can be replaced, and the publish output includes `Notice.txt` beside the app. The image does not install fontconfig, libheif, or libaom: this `.so` is linked only to glibc, and the API does not draw text.

At startup the process sets ImageMagick's width, height, area, and memory limits from `ImageConversion`, and bounds the disk pixel cache to that same memory budget.

## Project layout

```
ImageConverter.Model/     DTOs and enums
ImageConverter.Service/   ImageSharp conversion, the AVIF/HEIC bridge, and limits
ImageConverter.API/       ASP.NET Core host, CORS, rate limiting, and /health
ImageConverter.Tests/     API tests
frontend/                 TypeScript UI (source of truth for the Pages site)
```

`appsettings.Development.json` is gitignored. The shared defaults are in `appsettings.json`. Create the development file locally only if you want machine-specific overrides.

## Railway

The service builds `Dockerfile` and deploys from `main`. The image listens on `0.0.0.0:$PORT` and defaults `PORT` to **8080**, which is the port `https://imageconverter.up.railway.app` routes to. `GET /health` is the health check.

No environment variable is required for the Pages origin or for the port when the target port stays 8080. Set `ALLOWED_ORIGINS` only for extra browser origins. Do not set it to `*`.
