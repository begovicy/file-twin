# File Twin

Find files with matching contents before organizing a photo archive, downloads folder or backup. The scanner groups by size, filters large same-size buckets using sampled content, then fully hashes remaining candidates. It never deletes, moves or modifies the scanned files.

## Windows desktop application

Choose a folder, select a minimum file size, scan in the background, filter matching groups and inspect individual paths. Export an HTML or JSON report; nothing in the scanned folder is deleted or moved. The app uses a custom dark WPF interface with live scan metrics, searchable group previews, a matching-path inspector and keyboard focus states and requires Windows with the .NET 10 Desktop Runtime.

![Running desktop application with generated sample files](docs/desktop-review.png)

Download the Windows x64 ZIP from [the releases page](https://github.com/begovicy/file-twin/releases), extract it, and run FileTwin.Desktop.exe. The framework-dependent package requires the .NET 10 Desktop Runtime. The binary is not code-signed; source and SHA-256 checksum are provided for inspection. Alternatively, build and launch from source with the .NET 10 SDK on Windows:

```powershell
dotnet run --project desktop/FileTwin.Desktop.csproj -c Release
```

Version 0.4 adds sorting by logical duplicate bytes, file size, copy count or path; the filtered total helps prioritize large groups. Select a group and choose **Recheck content** to hash its current paths against the original scan fingerprint. Individual outcomes distinguish matches from changed or unverifiable paths. Rechecks are read-only and cancellable; a successful result is a point-in-time observation, not a guarantee that the files remain unchanged. No cleanup or deletion is performed.

The desktop app and CLI share the same scanner and report writer. The desktop self-test exercises a real scan, filtering, sorting, selection, changed-content detection, restored-content rechecking and report export on generated temporary files. It renders the running window into the screenshot.

## Command line (Windows, Linux, macOS)

Requires .NET 10 SDK to build from source.

```sh
dotnet build -c Release
dotnet run -c Release -- "/path/to/photos" --min-bytes 1 --html report.html
```

Open the report in your browser. Use `--json report.json` for machine-readable output; omit the report option for JSON on stdout. Output files must be new files outside the scanned directory. Exit codes: 0 completed, 1 partial scan (review reported issues), 2 invalid input or error, 130 cancelled.

![Generated example report](docs/example.png)

The example uses fabricated files. No real user file paths or contents are included.

## Measured content-reading efficiency

For buckets containing at least three files of at least 1 MiB each, the scanner reads three 64 KiB blocks (start, middle, end) per candidate before computing complete hashes. The sample fingerprint only eliminates nonmatches; every reported member still has a full SHA-256 digest. Use \`--full-hash-only\` to disable the prefilter. Reports retain schema 1 and include additive counters \`files_sampled\`, \`sample_bytes_read\` and \`full_hash_bytes_read\`. They measure bytes requested from file streams, not physical disk traffic or elapsed-time speedup.

Reproduce a deterministic comparison with \`python tools/benchmark_sampling.py\` after building the CLI. The benchmark uses fabricated equal-size files, true duplicates and a deliberate sample collision. Both modes must report identical groups. Sampling can add overhead when many candidates have matching sampled blocks; it is not universally faster.

![Measured synthetic content-reading comparison](docs/sampling-benchmark.svg)

## What the report means

Groups share byte length and SHA-256. Names and extensions need not match. Files are rechecked for size and timestamp changes; this is best-effort, not a filesystem snapshot or proof against hostile concurrent changes. Hard links may refer to the same underlying storage, so logical duplicate bytes are **not** guaranteed recoverable disk space. Zero-length files are omitted unless explicitly requested with `--min-bytes 0`. Links and reparse points are skipped and flagged. The program is designed for ordinary trusted desktop directories, not hostile trees, virtual filesystems or special Unix device/FIFO entries. Scan only folders you intend to inspect.

The HTML report is self-contained and uses escaped file paths. No internet service, account or third-party runtime package is required. Reports may contain private filenames, so review before sharing. No automatic deletion is implemented.

## Tests

```sh
python tests/integration.py
```

The integration runner builds the project and tests duplicate grouping, same-size nonmatches, nested files, empty files, thresholds, report escaping, non-overwrite behavior and unchanged source bytes, sample collisions and exact result equivalence against the full-hash baseline. Python is only needed for tests. On Windows, additionally build the desktop project and run its UI self-test (use a new output path):

```powershell
dotnet build desktop/FileTwin.Desktop.csproj -c Release
$exe = 'desktop/bin/Release/net10.0-windows/FileTwin.Desktop.exe'
$p = Start-Process $exe -ArgumentList '--self-test','ui-test.png' -Wait -PassThru
if ($p.ExitCode -ne 0) { throw 'UI self-test failed' }
```

MIT licensed. See [security](SECURITY.md).
