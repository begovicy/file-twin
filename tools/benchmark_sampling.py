"""Compare logical stream bytes on a deterministic synthetic corpus."""
import json
from pathlib import Path
import subprocess
import tempfile
ROOT=Path(__file__).resolve().parents[1]
DLL=ROOT/"bin/Release/net10.0/file-twin.dll"
def main():
    size=4*1024*1024
    with tempfile.TemporaryDirectory() as d:
        p=Path(d)
        for i in range(32):
            (p/f"file-{i:02}.bin").write_bytes(bytes([i])*size)
        (p/"duplicate.bin").write_bytes(bytes(size))
        collision=bytearray(size);collision[512000]=1
        (p/"sample-collision.bin").write_bytes(collision)
        def run(*args):
            return json.loads(subprocess.check_output(["dotnet",str(DLL),d,*args]))
        baseline=run("--full-hash-only");sampled=run()
        assert baseline["groups"]==sampled["groups"] and baseline["complete"] and sampled["complete"]
        assert len(sampled["groups"])==1 and sampled["logical_duplicate_bytes"]==size
    b=baseline["full_hash_bytes_read"];s=sampled["sample_bytes_read"]+sampled["full_hash_bytes_read"]
    report={"corpus":"34 generated 4 MiB files; one identical pair and one sample collision","baseline_full_hash_bytes":b,"sampled_total_bytes":s,"sample_bytes":sampled["sample_bytes_read"],"sampled_full_hash_bytes":sampled["full_hash_bytes_read"],"equal_groups":True,"read_reduction_percent":100*(1-s/b)}
    (ROOT/"docs/sampling-benchmark.json").write_text(json.dumps(report,indent=2)+"\n",encoding="utf-8")
    out=['<svg xmlns="http://www.w3.org/2000/svg" width="960" height="296" viewBox="0 0 960 296" role="img" aria-labelledby="title"><title id="title">Synthetic comparison of file content bytes read</title><rect width="960" height="296" rx="12" fill="#151b23"/><g font-family="Arial,sans-serif"><text x="30" y="39" font-size="21" font-weight="bold" fill="#e8edf3">Exact matches, less content read</text><text x="30" y="62" font-size="13" fill="#adbac7">34 generated 4 MiB files · same duplicate group in both modes</text>']
    for i,(label,v,color) in enumerate([("Full hash only",b,"#647687"),("Sample + full hash",s,"#89d6cb")]):
        y=92+i*62
        out.append(f'<text x="30" y="{y+14}" font-size="13" fill="#dfe7ef">{label}</text><rect x="200" y="{y}" width="690" height="24" rx="4" fill="#27323e"/><rect x="200" y="{y}" width="{690*v/b:.2f}" height="24" rx="4" fill="{color}"/><text x="925" y="{y+17}" text-anchor="end" font-size="13" fill="#e8edf3">{v/1048576:.2f} MiB</text>')
    out.append(f'<text x="30" y="239" font-size="24" fill="#89d6cb" font-weight="bold">{report["read_reduction_percent"]:.1f}% fewer stream bytes</text><text x="30" y="267" font-size="12" fill="#adbac7">Synthetic workload; not a disk-throughput or elapsed-time benchmark. Full hashes verify all reported matches.</text></g></svg>')
    (ROOT/"docs/sampling-benchmark.svg").write_text("".join(out),encoding="utf-8")
    print(json.dumps(report))
if __name__=="__main__":main()
