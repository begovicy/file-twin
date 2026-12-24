# File Twin

Find files with matching contents before organizing a photo archive, downloads folder or backup. The scanner groups by size and hashes only files in same-size buckets. It never deletes, moves or modifies the scanned files.

## Run

Requires .NET 10 SDK to build from source.

```sh
dotnet build -c Release
dotnet run -c Release -- "/path/to/photos" --min-bytes 1 --html report.html
```

Open the report in your browser. Use `--json report.json` for machine-readable output; omit the report option for JSON on stdout. Output files must be new files outside the scanned directory. Exit codes: 0 completed, 1 partial scan (review reported issues), 2 invalid input or error, 130 cancelled.

![Generated example report](docs/example.png)

The example uses fabricated files. No real user file paths or contents are included.

## What the report means

Groups share byte length and SHA-256. Names and extensions need not match. Files are rechecked for size and timestamp changes; this is best-effort, not a filesystem snapshot or proof against hostile concurrent changes. Hard links may refer to the same underlying storage, so logical duplicate bytes are **not** guaranteed recoverable disk space. Zero-length files are omitted unless explicitly requested with `--min-bytes 0`. Links and reparse points are skipped and flagged. The program is designed for ordinary trusted desktop directories, not hostile trees, virtual filesystems or special Unix device/FIFO entries. Scan only folders you intend to inspect.

The HTML report is self-contained and uses escaped file paths. No internet service, account or third-party runtime package is required. Reports may contain private filenames, so review before sharing. No automatic deletion is implemented.

## Tests

```sh
python tests/integration.py
```

The integration runner builds the project and tests duplicate grouping, same-size nonmatches, nested files, empty files, thresholds, report escaping, non-overwrite behavior and unchanged source bytes. Python is only needed for tests.

MIT licensed. See [security](SECURITY.md).
