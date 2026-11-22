from pathlib import Path
import shutil
import zipfile
from xml.etree import ElementTree as ET

src = Path(__file__).resolve().parents[1] / (
    "Docs/requirements/Software_Requirements_Specification_Smart_Nutrition_Premium_Original_Title_Style.docx"
)
backup = src.with_suffix(".docx.bak-fr030")
if not backup.exists():
    shutil.copy2(src, backup)

with zipfile.ZipFile(src, "r") as zin:
    files = {name: zin.read(name) for name in zin.namelist()}

xml = files["word/document.xml"].decode("utf-8")
positions = []
start = 0
while True:
    pos = xml.find(">FR-030</w:t>", start)
    if pos < 0:
        break
    positions.append(pos)
    start = pos + 1

updated = None
for pos in positions:
    window = xml[pos : pos + 6000]
    if (
        "Weekly Nutrition Report" in window
        and ">Draft</w:t>" in window
        and ">FR-031</w:t>" in window
    ):
        fr031 = window.find(">FR-031</w:t>")
        draft = window.find(">Draft</w:t>")
        if 0 <= draft < fr031:
            abs_gt = pos + draft
            updated = xml[: abs_gt + 1] + "Implemented" + xml[abs_gt + 1 + len("Draft") :]
            print("Updated Draft at", abs_gt)
            break

if updated is None:
    raise SystemExit("No suitable Draft window")

files["word/document.xml"] = updated.encode("utf-8")
tmp = src.with_suffix(".docx.tmp")
with zipfile.ZipFile(tmp, "w", compression=zipfile.ZIP_DEFLATED) as zout:
    for name, data in files.items():
        zout.writestr(name, data)
tmp.replace(src)

W = "{http://schemas.openxmlformats.org/wordprocessingml/2006/main}"
with zipfile.ZipFile(src, "r") as zin:
    xml2 = zin.read("word/document.xml").decode("utf-8")
root2 = ET.fromstring(xml2)
paras2 = list(root2.iter(W + "p"))
texts2 = ["".join((n.text or "") for n in p.iter(W + "t")).strip() for p in paras2]
for i, t in enumerate(texts2):
    if t == "FR-030" and i + 4 < len(texts2) and texts2[i + 1] == "Weekly Nutrition Report":
        print("STATUS", texts2[i + 4])
print("done")
