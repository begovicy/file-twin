"""Integration tests for the built CLI, with only temporary generated files."""
from pathlib import Path
import hashlib
import json
import subprocess
import tempfile
import unittest

ROOT=Path(__file__).resolve().parents[1]
DLL=ROOT/"bin/Release/net10.0/file-twin.dll"

class Tests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        subprocess.run(["dotnet","build","-c","Release"],cwd=ROOT,check=True)
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.base=Path(self.temp.name)
        self.root=self.base/"data";self.root.mkdir()
        (self.root/"nested").mkdir()
        for name,data in {"a.txt":b"abc","nested/b.bin":b"abc","c.txt":b"xyz","one":b"","two":b""}.items():
            (self.root/name).write_bytes(data)
    def call(self,*args):
        return subprocess.run(["dotnet",str(DLL),str(self.root),*map(str,args)],capture_output=True,text=True,encoding="utf-8")
    def test_matching_content(self):
        result=self.call()
        self.assertEqual(result.returncode,0,result.stderr)
        r=json.loads(result.stdout)
        self.assertEqual(r["files_inspected"],5)
        self.assertEqual(r["logical_duplicate_bytes"],3)
        self.assertEqual(r["groups"][0]["sha256"],hashlib.sha256(b"abc").hexdigest())
        self.assertEqual(r["groups"][0]["paths"],["a.txt","nested/b.bin"])
    def test_empty_opt_in(self):
        r=json.loads(self.call("--min-bytes","0").stdout)
        self.assertEqual(len(r["groups"]),2)
    def test_threshold(self):
        self.assertEqual(json.loads(self.call("--min-bytes","4").stdout)["groups"],[])
    def test_html_escape(self):
        (self.root/"a & b.txt").write_bytes(b"abc")
        out=self.base/"report.html"
        self.assertEqual(self.call("--html",out).returncode,0)
        self.assertIn("a &amp; b.txt",out.read_text(encoding="utf-8"))
        self.assertIn("No files were removed",out.read_text(encoding="utf-8"))
    def test_no_overwrite(self):
        out=self.base/"report.json";out.write_text("untouched")
        self.assertEqual(self.call("--json",out).returncode,2)
        self.assertEqual(out.read_text(),"untouched")
    def test_no_report_in_root(self):
        out=self.root/"report.json"
        self.assertEqual(self.call("--json",out).returncode,2)
        self.assertFalse(out.exists())
    def test_unchanged_sources(self):
        before={p.relative_to(self.root):p.read_bytes() for p in self.root.rglob("*") if p.is_file()}
        self.assertEqual(self.call().returncode,0)
        self.assertEqual(before,{p.relative_to(self.root):p.read_bytes() for p in self.root.rglob("*") if p.is_file()})
    def test_sampling_matches_full_hash_and_counts_io(self):
        # Equal-length files: unique sampled blocks, true duplicates, and
        # a deliberate sample collision whose unsampled byte differs.
        size=1024*1024
        for n in range(12):
            (self.root/f"large-{n}.bin").write_bytes(bytes([n])*size)
        original=(self.root/"large-0.bin").read_bytes()
        (self.root/"copy.bin").write_bytes(original)
        collision=bytearray(original);collision[200000]=1
        (self.root/"collision.bin").write_bytes(collision)
        a=self.call();b=self.call("--full-hash-only")
        self.assertEqual(a.returncode,0,a.stderr);self.assertEqual(b.returncode,0,b.stderr)
        a,b=json.loads(a.stdout),json.loads(b.stdout)
        self.assertEqual(a["groups"],b["groups"])
        self.assertEqual(a["logical_duplicate_bytes"],b["logical_duplicate_bytes"])
        self.assertEqual(a["files_sampled"],14)
        self.assertEqual(a["sample_bytes_read"],14*3*65536)
        self.assertEqual(b["files_sampled"],0)
        self.assertEqual(a["files_hashed"],6)
        self.assertLess(a["sample_bytes_read"]+a["full_hash_bytes_read"],b["full_hash_bytes_read"])
    def test_extension_inventory(self):
        (self.root/"copy.TXT").write_bytes(b"abc")
        r=json.loads(self.call().stdout)
        self.assertEqual(r["matching_paths"],3)
        self.assertEqual(r["matching_path_bytes"],9)
        self.assertEqual(r["extension_inventory"],[
            {"extension":".txt","paths":2,"path_bytes":6},
            {"extension":".bin","paths":1,"path_bytes":3}])
        out=self.base/"extension.html"
        self.assertEqual(self.call("--html",out).returncode,0)
        self.assertIn("Matching paths by extension",out.read_text(encoding="utf-8"))
    def test_invalid_threshold(self):
        self.assertEqual(self.call("--min-bytes","-1").returncode,2)

if __name__=="__main__":unittest.main(verbosity=2)
