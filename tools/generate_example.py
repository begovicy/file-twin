"""Generate a report from synthetic files and capture it in a real browser."""
from pathlib import Path
import subprocess
import tempfile
from playwright.sync_api import sync_playwright

ROOT=Path(__file__).resolve().parents[1]
def main():
    subprocess.run(["dotnet","build","-c","Release"],cwd=ROOT,check=True)
    docs=ROOT/"docs";docs.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory() as tmp:
        root=Path(tmp)/"archive";root.mkdir()
        for name,data in {
            "photos/holiday-copy.jpg":b"synthetic-image-example"*40000,
            "backup/holiday.jpg":b"synthetic-image-example"*40000,
            "documents/notes.txt":b"fabricated notes"*100,
            "backup/notes-copy.txt":b"fabricated notes"*100,
            "downloads/notes.txt":b"fabricated notes"*100,
            "audio/demo.wav":b"not real audio"*50000,
            "backup/demo.wav":b"not real audio"*50000,
            "unique.txt":b"one unique example",
        }.items():
            path=root/name;path.parent.mkdir(parents=True,exist_ok=True);path.write_bytes(data)
        out=Path(tmp)/"report.html"
        subprocess.run(["dotnet",str(ROOT/"bin/Release/net10.0/file-twin.dll"),str(root),"--html",str(out)],check=True)
        (docs/"example.html").write_bytes(out.read_bytes())
        with sync_playwright() as p:
            chrome=Path("C:/Program Files/Google/Chrome/Application/chrome.exe")
            browser=p.chromium.launch(executable_path=str(chrome) if chrome.exists() else None,headless=True)
            page=browser.new_page(viewport={"width":1280,"height":1000})
            page.goto(out.as_uri())
            assert page.locator("article").count()==3
            page.screenshot(path=str(docs/"example.png"),full_page=True)
            browser.close()
    print("Generated and inspected three duplicate groups in actual HTML report.")
if __name__=="__main__":main()
