"""Decodes the QR PNGs the tests wrote and compares them with the text they hold.

    dotnet run -c Release -- <folder>
    python -I qr_check.py <folder>

Uses ZXing (pip install zxing-cpp; the decoder family phone scanners use) at several sizes and with
blur, as a phone filming a monitor sees it. Without it, OpenCV checks the plain codes only: its
detector rejects rounded finder corners that phone scanners read fine.
"""
import glob, os, sys
import cv2

try:
    import zxingcpp
    decode = lambda im: [b.text for b in zxingcpp.read_barcodes(im)]
    kinds = ("plain", "styled")
except ImportError:
    det = cv2.QRCodeDetectorAruco()
    decode = lambda im: [det.detectAndDecode(im)[0]]
    kinds = ("plain",)
    print("zxing-cpp not installed: checking the plain codes only")

folder = sys.argv[1]
bad = 0
for txt in sorted(glob.glob(os.path.join(folder, "qr*.txt"))):
    want = open(txt, encoding="utf-8").read()
    for kind in kinds:
        img = cv2.imread(txt[:-4] + f"-{kind}.png")
        results = []
        for scale in (1.0, 0.6, 0.4):
            for blur in (0, 3):
                im = cv2.resize(img, None, fx=scale, fy=scale, interpolation=cv2.INTER_AREA)
                if blur:
                    im = cv2.GaussianBlur(im, (blur, blur), 0)
                im = cv2.copyMakeBorder(im, 60, 60, 60, 60, cv2.BORDER_CONSTANT, value=(32, 32, 32))
                results.append(want in decode(im))
        ok = all(results) if kind == "styled" or "zxingcpp" in sys.modules else results[0]
        bad += not ok
        print(("ok  " if ok else "FAIL") + f" {os.path.basename(txt)[:-4]} {kind}: {sum(results)}/{len(results)} sizes/blurs decoded")
sys.exit(1 if bad else 0)
