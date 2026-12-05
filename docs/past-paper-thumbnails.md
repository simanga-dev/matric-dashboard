# Past paper thumbnails

Each thumbnail is page one of a past paper PDF, scaled so its longest side is at
most 480 pixels (aspect ratio kept, transparency painted white), and encoded as
WebP. Images are stored at `thumbnails/<original paper object key>.webp`,
outside the catalog prefix.

The public endpoint `GET /api/v1/past-papers/{id}/thumbnail` resolves the paper
through the catalog and streams its image with a one-day cache lifetime.
Missing thumbnails return 404; cards display "Preview unavailable".

## Server-side generation

The API generates thumbnails in an isolated child process,
`MatricDasbhoard.ThumbnailRenderer` (PDFium via the `PDFtoImage` NuGet package,
plus SkiaSharp). The API never loads PDFium itself, so a malicious or broken PDF
that crashes, hangs, or exhausts memory only takes down the child. There are two
triggers:

- **On upload.** After `POST /api/v1/past-papers` stores a PDF, it queues a
  one-off Hangfire job for the new key on the dedicated `thumbnails` queue,
  which has a single worker, so a burst of uploads waits there instead of
  occupying the default workers. The upload succeeds even if queueing
  fails; the daily backfill then picks the paper up. Transient failures (storage
  or renderer unavailable) are retried up to 3 times. Permanent failures are not
  retried.
- **Daily backfill.** The recurring job `past-paper-thumbnail-backfill` runs at
  03:30 UTC and is never retried by Hangfire. It lists `exam_papers/` and
  `thumbnails/exam_papers/` and renders thumbnails for PDFs that have neither a
  thumbnail nor a failure marker. Invalid keys and objects above the 50 MB upload
  limit are skipped without being downloaded. It processes one PDF at a time,
  keeps going if one paper throws, stops cleanly on shutdown, and logs generated,
  skipped, and failed counts. It appears on the admin jobs page, where it can be
  triggered manually after a bulk import.

Both triggers need `JobScheduling:Enabled=true`. With scheduling disabled,
uploads still work, but no thumbnail is generated.

### Failures and markers

A corrupt, encrypted, or empty PDF, a renderer crash (death by signal after the
renderer reported it had started, including the OOM killer), a render that
exceeds the timeout, and missing or malformed output are permanent: the same
file fails the same way again. The service
then writes a small JSON marker at `thumbnails/<paper key>.failed` (reason and
UTC timestamp), and neither the backfill nor a later upload job retries it.
Generating with `force` ignores the marker, and a successful render deletes it.
To retry a paper after fixing it, delete its marker object; the next backfill
picks it up.

A missing renderer, a renderer that fails to start, the renderer's
unexpected-error exit (`3`), any other or unknown exit code (including .NET host
errors such as a missing runtime), and temp-file or storage errors are
transient. They leave no marker and are retried, so a broken deployment never
marks papers as failed.

Job arguments are re-validated: the key must parse as a catalog key and must not
contain `..`, `\`, `//`, or control characters.

### Child process contract

- Command: `dotnet thumbnail-renderer/MatricDasbhoard.ThumbnailRenderer.dll
  <input.pdf> <output.webp>`, started without a shell (`ArgumentList`) and with
  an allow-listed environment (`PATH`, `DOTNET_ROOT`, the heap cap, the
  watchdog deadline, diagnostics off). The two paths and the deadline are its
  only inputs; it opens no network connections.
- Exit codes: `0` ok; `2` (permanent) for an invalid, encrypted, empty, or
  oversized PDF and for any failure while rendering or encoding once the input
  is open, including managed out-of-memory; `3` (transient) for argument,
  platform, and input or output file access errors. The renderer prints
  `matric-thumbnail-renderer:started` to stdout as soon as it runs. A signal
  exit (reported as 128 + signal) counts as a crash only after that marker,
  because .NET host errors exit with truncated codes in the same range before
  the renderer starts. Any other code is transient.
- On Linux the child writes `1000` to `/proc/self/oom_score_adj` (best effort),
  so the kernel kills it before the API under memory pressure. Its managed heap
  is capped by `DOTNET_GCHeapHardLimit` (from `HeapLimitMb`); PDFium's native
  memory is not, which is why the OOM preference matters.
- On timeout or cancellation the API kills the whole process tree. As a
  backstop, the child runs a watchdog thread that calls `Environment.FailFast`
  after `MATRIC_THUMBNAIL_WATCHDOG_SECONDS` (the API timeout plus 5 seconds),
  so it can never outlive the API's timeout even if the API dies first.
- Only one render runs at a time per API process, and that slot also covers
  copying the PDF to temp, so at most one PDF sits in the temp directory. stdout and stderr are drained with a size cap and logged
  truncated; they are never returned to clients. The output is size-capped and
  must carry a RIFF/WEBP header. Both temp files are always deleted.

### Configuration

`ThumbnailRenderer` section (validated at startup):

| Key | Default | Meaning |
| --- | --- | --- |
| `RendererPath` | `thumbnail-renderer/MatricDasbhoard.ThumbnailRenderer.dll` | Must resolve to a `.dll` under the API folder (startup fails otherwise). Runs through the `dotnet` host. |
| `TimeoutSeconds` | `30` | Hard limit per render (1 to 300). |
| `HeapLimitMb` | `256` | Child managed heap cap (32 to 4096). |
| `TempDirectory` | empty (system temp, `/tmp`) | Where the PDF and image are spooled. |

### Build, publish, and runtime requirements

- Building or publishing `MatricDasbhoard.WebApi` builds the renderer and copies
  it to `thumbnail-renderer/` next to the API (via
  `MatricDasbhoard.ThumbnailRenderer/ThumbnailRenderer.targets`). Publish keeps
  only the `linux-x64` and `linux-arm64` native libraries (about 34 MB); override
  with `/p:ThumbnailRendererPublishRuntimes=...`.
- The backend Dockerfile must copy the renderer project file and
  `ThumbnailRenderer.targets` before `dotnet restore`.
- PDFium and SkiaSharp only need glibc, so the stock
  `mcr.microsoft.com/dotnet/aspnet:10.0` image works without extra apt packages,
  including as a non-root user with all capabilities dropped.
- Each PDF is copied to the temp directory (capped at the 50 MB upload limit,
  one at a time).
  If the container root filesystem is read-only, mount a writable tmpfs on
  `/tmp` (128 MB is plenty; `noexec` is fine). Without one, generation fails as
  transient and is retried.

## Bulk local imports (optional)

`scripts/upload_nsc_papers_to_s3.py` can still render thumbnails locally with
Poppler when importing many papers at once. The server backfill makes this
optional: papers uploaded without thumbnails get them on the next daily run, or
right away if you trigger the backfill job from the admin jobs page.

Install Poppler (`pdftoppm`), then install Python dependencies:

```sh
python3 -m venv .venv-thumbnails
.venv-thumbnails/bin/pip install boto3 Pillow
```

Use the same `FILE_STORAGE_ENDPOINT`, `FILE_STORAGE_ACCESS_KEY`,
`FILE_STORAGE_SECRET_KEY`, and `FILE_STORAGE_BUCKET` environment variables as
the existing uploader. Do not commit credentials.

The script generates thumbnails during normal uploads. To backfill images for
PDFs that are already in storage and available under `data/nsc/exam_papers`:

```sh
.venv-thumbnails/bin/python scripts/upload_nsc_papers_to_s3.py --thumbnails-only
```

Existing images are skipped. Add `--force` to regenerate them; in
`--thumbnails-only` mode the original PDFs are never re-uploaded. Storage-only
papers must first be downloaded to the matching local folder structure.
Corrupt or encrypted PDFs are reported as failures and can be retried.
