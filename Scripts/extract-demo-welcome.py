from pathlib import Path
import re

landing = Path(r"c:\Users\DELL\Desktop\fyp") / "Smart%20Nutrition%20-%20Landing%20%26%20App%20Concept.html"
design = Path(r"c:\Users\DELL\Desktop\fyp") / "Smart Nutrition - Design System.html"

for label, path in [("LANDING", landing), ("DESIGN", design)]:
    text = path.read_text(encoding="utf-8", errors="ignore")
    text = re.sub(r'src="data:[^"]+"', 'src="DATA"', text)
    text = re.sub(r"url\(data:[^)]+\)", "url(DATA)", text)
    body = re.search(r"<body[^>]*>(.*)</body>", text, re.I | re.S)
    b = body.group(1) if body else text
    b = re.sub(r"<style[^>]*>.*?</style>", "", b, flags=re.I | re.S)
    b = re.sub(r"<script[^>]*>.*?</script>", "", b, flags=re.I | re.S)
    # Find welcome / home / phone mock sections
    for needle in ["Welcome", "Get Started", "Your Nutrition", "Create account", "device", "screen", "collage", "tile"]:
        idx = b.lower().find(needle.lower())
        print(f"\n==== {label} hit {needle!r} at {idx} ====")
        if idx >= 0:
            print(b[max(0, idx - 200) : idx + 800].replace("\n", " ")[:1000])
