# Open Forge — генерує src/OpenForge.App/Themes/Icons.xaml з SVG-іконок Lucide (ISC).
# Використання:  python -I tools/gen_icons.py <тека з .svg іконками lucide-static/icons>
# Кожна іконка стає ресурсом Geometry з ключем «Icon.<Назва>» (24×24, лише контур — малюється штрихом).
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ICONS = [
    "arrow-up", "arrow-up-down", "bell", "book-open", "bot", "brain", "check", "chevron-down", "chevron-left",
    "chevron-right", "chevron-up", "circle-check", "circle-help", "circle-x", "clock", "columns-3", "command",
    "copy", "cpu", "download", "ellipsis", "external-link", "eye", "file-code", "file-text", "folder",
    "folder-code", "folder-open", "gauge", "git-compare", "globe", "hard-drive", "history", "image", "info",
    "keyboard", "languages", "layers", "library", "list-filter", "lock", "memory-stick", "message-square",
    "message-square-plus", "mic", "microchip", "monitor", "moon", "package", "panel-left", "panel-right",
    "paperclip", "pencil", "pin", "play", "plus", "power", "refresh-cw", "rotate-ccw", "search", "send",
    "settings", "share", "shield", "smartphone", "sparkles", "square", "square-pen", "square-terminal", "star",
    "sun", "sun-moon", "tag", "trash-2", "triangle-alert", "undo-2", "usb", "volume-2", "wand-sparkles", "wifi",
    "x", "zap",
]


def num(v):
    return float(v) if v is not None else 0.0


def fmt(v):
    s = ("%.3f" % v).rstrip("0").rstrip(".")
    return s if s not in ("-0", "") else "0"


def circle(cx, cy, r):
    return "M%s,%s A%s,%s 0 1 0 %s,%s A%s,%s 0 1 0 %s,%s Z" % (
        fmt(cx - r), fmt(cy), fmt(r), fmt(r), fmt(cx + r), fmt(cy), fmt(r), fmt(r), fmt(cx - r), fmt(cy))


def ellipse(cx, cy, rx, ry):
    return "M%s,%s A%s,%s 0 1 0 %s,%s A%s,%s 0 1 0 %s,%s Z" % (
        fmt(cx - rx), fmt(cy), fmt(rx), fmt(ry), fmt(cx + rx), fmt(cy), fmt(rx), fmt(ry), fmt(cx - rx), fmt(cy))


def rect(x, y, w, h, rx, ry):
    if rx <= 0 and ry <= 0:
        return "M%s,%s H%s V%s H%s Z" % (fmt(x), fmt(y), fmt(x + w), fmt(y + h), fmt(x))
    rx = rx or ry
    ry = ry or rx
    rx, ry = min(rx, w / 2), min(ry, h / 2)
    a = lambda ex, ey: "A%s,%s 0 0 1 %s,%s" % (fmt(rx), fmt(ry), fmt(ex), fmt(ey))
    return " ".join([
        "M%s,%s" % (fmt(x + rx), fmt(y)), "H%s" % fmt(x + w - rx), a(x + w, y + ry),
        "V%s" % fmt(y + h - ry), a(x + w - rx, y + h), "H%s" % fmt(x + rx), a(x, y + h - ry),
        "V%s" % fmt(y + ry), a(x + rx, y), "Z"])


def points(p, close):
    nums = [float(n) for n in re.findall(r"-?\d*\.?\d+(?:e-?\d+)?", p)]
    pts = ["%s,%s" % (fmt(nums[i]), fmt(nums[i + 1])) for i in range(0, len(nums) - 1, 2)]
    return "M" + pts[0] + " L" + " ".join(pts[1:]) + (" Z" if close else "")


def normalize_path(d):
    # Розділяємо компактні прапорці дуг SVG («a2 2 0 012 2» → «a2 2 0 0 1 2 2»), бо WPF їх не розуміє.
    # Окремий <path> у SVG починається з (0,0), тож початкове відносне «m» — насправді абсолютне. Коли ми
    # склеюємо кілька контурів в одну геометрію, перетворюємо його на «M x y» (+ «l …» для решти пар).
    out = []
    first = True
    for m in re.finditer(r"([MmLlHhVvCcSsQqTtAaZz])([^MmLlHhVvCcSsQqTtAaZz]*)", d):
        cmd, args = m.group(1), m.group(2).strip()
        if first and cmd == "m":
            nums = re.findall(r"-?\d*\.?\d+(?:e-?\d+)?", args.replace(",", " "))
            out.append("M" + " ".join(nums[:2]))
            if len(nums) > 2:
                out.append("l" + " ".join(nums[2:]))
            first = False
            continue
        first = False
        if cmd in "Aa" and args:
            toks = re.findall(r"-?\d*\.?\d+(?:e-?\d+)?", args.replace(",", " "))
            # Якщо кількість чисел не кратна 7 — прапорці злиплися; розбираємо вручну.
            if len(toks) % 7 != 0:
                toks, s = [], args.replace(",", " ")
                i, field = 0, 0
                while i < len(s):
                    if s[i] in " \t":
                        i += 1
                        continue
                    if field % 7 in (3, 4):
                        toks.append(s[i]); i += 1
                    else:
                        mm = re.match(r"-?\d*\.?\d+(?:e-?\d+)?", s[i:])
                        toks.append(mm.group(0)); i += len(mm.group(0))
                    field += 1
            args = " ".join(toks)
        out.append(cmd + args)
    return " ".join(out)


def convert(svg_path):
    root = ET.parse(svg_path).getroot()
    parts = []
    for el in root.iter():
        tag = el.tag.split("}")[-1]
        g = el.get
        if tag == "path":
            parts.append(normalize_path(g("d")))
        elif tag == "circle":
            parts.append(circle(num(g("cx")), num(g("cy")), num(g("r"))))
        elif tag == "ellipse":
            parts.append(ellipse(num(g("cx")), num(g("cy")), num(g("rx")), num(g("ry"))))
        elif tag == "rect":
            parts.append(rect(num(g("x")), num(g("y")), num(g("width")), num(g("height")), num(g("rx")), num(g("ry"))))
        elif tag == "line":
            parts.append("M%s,%s L%s,%s" % (fmt(num(g("x1"))), fmt(num(g("y1"))), fmt(num(g("x2"))), fmt(num(g("y2")))))
        elif tag == "polyline":
            parts.append(points(g("points"), False))
        elif tag == "polygon":
            parts.append(points(g("points"), True))
    return " ".join(parts)


def key(name):
    return "".join(p.capitalize() for p in name.replace("-", " ").split())


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    src = Path(sys.argv[1])
    out = Path(__file__).resolve().parent.parent / "src" / "OpenForge.App" / "Themes" / "Icons.xaml"
    lines = [
        '<!-- Open Forge — іконки Lucide (https://lucide.dev, ліцензія ISC). Згенеровано tools/gen_icons.py — не редагуй вручну. -->',
        '<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"',
        '                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">',
    ]
    for name in ICONS:
        lines.append('    <Geometry x:Key="Icon.%s">%s</Geometry>' % (key(name), convert(src / (name + ".svg"))))
    lines.append("</ResourceDictionary>")
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("Іконок:", len(ICONS), "→", out)


if __name__ == "__main__":
    main()
