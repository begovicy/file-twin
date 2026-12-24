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
    def test_invalid_threshold(self):
        self.assertEqual(self.call("--min-bytes","-1").returncode,2)

if __name__=="__main__":unittest.main(verbosity=2)
