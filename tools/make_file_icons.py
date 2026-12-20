#!/usr/bin/env python3
"""Draws the icons of file types (assets/files/*.ico) and the list for the installer (setup-types.iss).
A page with a coloured label, the pen of ArtCore Notepad in the corner. Needs Pillow and the font Inter (OFL)."""
import os, sys
from PIL import Image, ImageDraw, ImageFont, ImageFilter

root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
FONT = sys.argv[1] if len(sys.argv) > 1 else "/usr/share/fonts/opentype/inter/InterDisplay-ExtraBold.otf"

# id, label, colour of the label, colour of the text, name in Russian and English, extensions
TYPES = [
    ("php",  "PHP",  "#6E5BAA", "#fff", "Файл PHP", "PHP file", "php php3 php4 php5 php7 php8 phtml inc"),
    ("tpl",  "TPL",  "#9C5DB8", "#fff", "Шаблон", "Template", "tpl twig blade latte"),
    ("html", "HTML", "#E34C26", "#fff", "Страница HTML", "HTML page", "htm html shtml xhtml"),
    ("css",  "CSS",  "#2965F1", "#fff", "Стили CSS", "CSS style sheet", "css"),
    ("scss", "SCSS", "#C6538C", "#fff", "Стили SCSS", "SCSS style sheet", "scss sass less"),
    ("js",   "JS",   "#F0D23C", "#2b2b2b", "Файл JavaScript", "JavaScript file", "js mjs cjs jsx"),
    ("ts",   "TS",   "#3178C6", "#fff", "Файл TypeScript", "TypeScript file", "ts tsx mts"),
    ("json", "{ }",  "#C9A227", "#fff", "Файл JSON", "JSON file", "json jsonc webmanifest map"),
    ("xml",  "XML",  "#E8800E", "#fff", "Файл XML", "XML file", "xml xsd xsl xslt rss atom plist"),
    ("svg",  "SVG",  "#F5A623", "#fff", "Рисунок SVG", "SVG picture", "svg"),
    ("sql",  "SQL",  "#00758F", "#fff", "Запросы SQL", "SQL file", "sql"),
    ("md",   "MD",   "#3B87D6", "#fff", "Текст Markdown", "Markdown text", "md markdown"),
    ("txt",  "TXT",  "#7A8794", "#fff", "Текстовый файл", "Text file", "txt text nfo diz"),
    ("log",  "LOG",  "#8D6E63", "#fff", "Журнал", "Log file", "log"),
    ("cfg",  "CFG",  "#56707F", "#fff", "Настройки", "Settings file", "ini cfg conf config env htaccess editorconfig gitignore properties toml"),
    ("yml",  "YML",  "#CB2A2F", "#fff", "Файл YAML", "YAML file", "yml yaml"),
    ("csv",  "CSV",  "#21875A", "#fff", "Таблица CSV", "CSV table", "csv tsv"),
    ("py",   "PY",   "#3572A5", "#fff", "Файл Python", "Python file", "py pyw"),
    ("sh",   "SH",   "#3E9B35", "#fff", "Сценарий", "Shell script", "sh bash zsh"),
    ("ps",   "PS",   "#2C5591", "#fff", "Сценарий PowerShell", "PowerShell script", "ps1 psm1 psd1"),
    ("c",    "C",    "#5C6BC0", "#fff", "Файл C", "C file", "c h"),
    ("cpp",  "C++",  "#00599C", "#fff", "Файл C++", "C++ file", "cpp cc cxx hpp hh hxx"),
    ("cs",   "C#",   "#7B3F9E", "#fff", "Файл C#", "C# file", "cs csx"),
    ("java", "JAVA", "#D9681A", "#fff", "Файл Java", "Java file", "java kt kts"),
    ("go",   "GO",   "#00ADD8", "#fff", "Файл Go", "Go file", "go"),
    ("rs",   "RS",   "#B7410E", "#fff", "Файл Rust", "Rust file", "rs"),
    ("rb",   "RB",   "#CC342D", "#fff", "Файл Ruby", "Ruby file", "rb"),
    ("lua",  "LUA",  "#2C2D72", "#fff", "Файл Lua", "Lua file", "lua"),
    ("srt",  "SRT",  "#607D8B", "#fff", "Субтитры", "Subtitles", "srt sub ass vtt"),
]

LOGO = Image.open(os.path.join(root, "assets", "icon.png")).convert("RGBA")


def draw(t, size):
    _, label, color, ink, *_ = t
    k = 8                                   # drawn larger, then made smaller: smooth edges
    S = size * k
    u = S / 32.0
    im = Image.new("RGBA", (S, S))
    d = ImageDraw.Draw(im)
    small = size <= 24
    # the page with a folded corner
    l, top, r, b, fold = 5 * u, 1.5 * u, 27 * u, 30.5 * u, 7 * u
    if small: l, r = 4 * u, 28 * u
    page = [(l, top), (r - fold, top), (r, top + fold), (r, b), (l, b)]
    shadow = Image.new("RGBA", (S, S))
    ImageDraw.Draw(shadow).polygon([(x, y + 0.6 * u) for x, y in page], fill=(0, 0, 0, 70))
    im.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(0.6 * u)))
    d.polygon(page, fill="#FBFBFB", outline="#9AA3AB", width=max(k, int(0.55 * u)))
    d.polygon([(r - fold, top), (r - fold, top + fold), (r, top + fold)], fill="#D5DADF", outline="#9AA3AB", width=max(k, int(0.55 * u)))
    # lines of text on the page
    if not small:
        for i, w in enumerate((12, 9)):
            y = (5 + i * 2.3) * u
            d.rounded_rectangle((l + 3 * u, y, l + (3 + w) * u - (fold if i == 0 else 0) * 0.3, y + 1.1 * u), 0.5 * u, fill="#D9DEE3")
    # the label: wider than the page on the left, like the icons of Office
    lab = (1.5 * u, 10 * u, 24 * u, 19.5 * u) if not small else (1.5 * u, 14 * u, 30.5 * u, 27 * u)
    d.rounded_rectangle(lab, 2 * u, fill=color)
    text = label if not small or len(label) <= 3 else label[:1]
    # the font is as big as the label allows
    room_w, room_h = lab[2] - lab[0] - 2.2 * u, lab[3] - lab[1] - 3 * u
    fs = int(room_h * 1.38)
    while True:
        f = ImageFont.truetype(FONT, fs)
        x0, y0, x1, y1 = d.textbbox((0, 0), text, font=f)
        if (x1 - x0 <= room_w and y1 - y0 <= room_h) or fs < 4: break
        fs -= max(1, fs // 30)
    d.text(((lab[0] + lab[2]) / 2, (lab[1] + lab[3]) / 2), text, font=f, fill=ink, anchor="mm")
    out = im.resize((size, size), Image.LANCZOS)
    # the pen of the program in the corner, from 32 pixels on
    if size >= 32:
        n = round(size * 0.36)
        ring = Image.new("RGBA", (n + 2, n + 2))
        ImageDraw.Draw(ring).rounded_rectangle((0, 0, n + 1, n + 1), round(n * 0.25), fill="#FFFFFF")
        out.alpha_composite(ring, (size - n - 2, size - n - 2))
        out.alpha_composite(LOGO.resize((n, n), Image.LANCZOS), (size - n - 1, size - n - 1))
    return out


def main():
    sizes = [16, 20, 24, 32, 40, 48, 64, 256]
    for t in TYPES:
        imgs = [draw(t, s) for s in sizes]
        imgs[-1].save(os.path.join(root, "assets", "files", t[0] + ".ico"), sizes=[(s, s) for s in sizes], append_images=imgs[:-1])
    # the installer: a type for every icon, and the extensions that point to it
    q = lambda s: s.replace('"', '""')
    lines = ["; Made by tools/make_file_icons.py — do not change by hand.", "; Types of files with their own icons: \"Open with\", the Default apps page of Windows, Explorer."]
    reg = lines + ["[CustomMessages]"]
    for t in TYPES:
        reg.append(f"ru.Type_{t[0]}={t[4]}")
        reg.append(f"en.Type_{t[0]}={t[5]}")
    reg.append("")
    reg.append("[Registry]")
    caps = "Software\\ArtCore\\ArtCoreNotepad\\Capabilities"
    for t in TYPES:
        pid = "ArtCoreNotepad." + t[0]
        reg.append(f'Root: HKA; Subkey: "Software\\Classes\\{pid}"; ValueType: string; ValueData: "{{cm:Type_{t[0]}}}"; Flags: uninsdeletekey; Tasks: fileassoc')
        reg.append(f'Root: HKA; Subkey: "Software\\Classes\\{pid}\\DefaultIcon"; ValueType: string; ValueData: "{{app}}\\icons\\{t[0]}.ico"; Tasks: fileassoc')
        reg.append(f'Root: HKA; Subkey: "Software\\Classes\\{pid}\\shell\\open\\command"; ValueType: string; ValueData: """{{app}}\\{{#AppExe}}"" ""%1"""; Tasks: fileassoc')
        for e in t[6].split():
            reg.append(f'Root: HKA; Subkey: "Software\\Classes\\.{e}\\OpenWithProgids"; ValueType: string; ValueName: "{pid}"; ValueData: ""; Flags: uninsdeletevalue; Tasks: fileassoc')
            reg.append(f'Root: HKA; Subkey: "Software\\Classes\\Applications\\{{#AppExe}}\\SupportedTypes"; ValueType: string; ValueName: ".{e}"; ValueData: ""; Tasks: fileassoc')
            reg.append(f'Root: HKA; Subkey: "{caps}\\FileAssociations"; ValueType: string; ValueName: ".{e}"; ValueData: "{pid}"; Tasks: fileassoc')
    # .bat and .cmd stay with Windows (double click runs them): only "Edit with" in their menu,
    # and what 3.2.1–3.2.3 wrote for them is taken away again
    reg.append("")
    reg.append("; .bat and .cmd: only an item in the menu, they keep running on a double click")
    for e in ("bat", "cmd"):
        key = f"Software\\Classes\\SystemFileAssociations\\.{e}\\shell\\ArtCoreNotepad.edit"
        reg.append(f'Root: HKA; Subkey: "{key}"; ValueType: string; ValueData: "{{cm:EditWith}}"; Flags: uninsdeletekey')
        reg.append(f'Root: HKA; Subkey: "{key}"; ValueType: string; ValueName: "Icon"; ValueData: "{{app}}\\{{#AppExe}},0"')
        reg.append(f'Root: HKA; Subkey: "{key}\\command"; ValueType: string; ValueData: """{{app}}\\{{#AppExe}}"" ""%1"""')
        reg.append(f'Root: HKA; Subkey: "Software\\Classes\\.{e}\\OpenWithProgids"; ValueType: none; ValueName: "ArtCoreNotepad.bat"; Flags: deletevalue')
        reg.append(f'Root: HKA; Subkey: "Software\\Classes\\Applications\\{{#AppExe}}\\SupportedTypes"; ValueType: none; ValueName: ".{e}"; Flags: deletevalue')
        reg.append(f'Root: HKA; Subkey: "{caps}\\FileAssociations"; ValueType: none; ValueName: ".{e}"; Flags: deletevalue')
    reg.append('Root: HKA; Subkey: "Software\\Classes\\ArtCoreNotepad.bat"; Flags: deletekey')
    open(os.path.join(root, "setup-types.iss"), "w", encoding="utf-8-sig", newline="\r\n").write("\n".join(reg) + "\n")
    # a sheet of all of them, to look at
    cols = 10
    sheet = Image.new("RGBA", (cols * 80 + 20, ((len(TYPES) + cols - 1) // cols) * 150 + 20), "#f0f0f0")
    for i, t in enumerate(TYPES):
        x, y = 20 + (i % cols) * 80, 20 + (i // cols) * 150
        sheet.alpha_composite(draw(t, 64), (x, y))
        sheet.alpha_composite(draw(t, 32), (x + 16, y + 72))
        sheet.alpha_composite(draw(t, 16), (x + 24, y + 112))
    sheet.save("/tmp/file-icons.png")


main()
