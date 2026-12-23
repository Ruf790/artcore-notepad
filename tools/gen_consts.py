#!/usr/bin/env python3
"""Writes src/Notepad/Consts.g.cs: the Scintilla messages (M.*), its values (C.*) and the Font Awesome glyphs (Fa.*, FaB.*) that the code uses.
Run it after using a new one. Sources: third_party/scintilla/Scintilla.iface and Font Awesome's all.css (path as the argument)."""
import glob, os, re, sys
root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
css = open(sys.argv[1], encoding="utf-8").read() if len(sys.argv) > 1 else ""
out = os.path.join(root, "src/Notepad/Consts.g.cs")
code = "\n".join(open(f, encoding="utf-8").read() for f in glob.glob(root + "/src/Notepad/*.cs") if f != out)
iface = open(root + "/third_party/scintilla/Scintilla.iface", encoding="utf-8").read()
msgs = dict(re.findall(r"^(?:fun|get|set) \S+ (\w+)=(\d+)\(", iface, re.M))
vals = dict(re.findall(r"^val (\w+)=(\S+)", iface, re.M))
vals.update(("SCN_" + n.upper(), v) for n, v in re.findall(r"^evt void (\w+)=(\d+)", iface, re.M))
glyphs = {}
for sel, code_ in re.findall(r"((?:\.fa-[\w-]+::?before,?\s*)+)\{\s*content:\s*\"\\([0-9a-f]+)\"", css) + re.findall(r"((?:\.fa-[\w-]+,?\s*)+)\{\s*--fa:\s*\"\\([0-9a-f]+|[^\w])\"", css):
    for n in re.findall(r"\.fa-([\w-]+)", sel):
        glyphs[re.sub(r"-(\w)", lambda m: m[1].upper(), n[0].upper() + n[1:])] = code_ if code_.isalnum() else "%x" % ord(code_)
bad = []
def block(cls, names, table, fmt):
    r = []
    for n in sorted(names):
        if n not in table: bad.append(cls + "." + n); continue
        r.append("        " + fmt(n, table[n]))
    return "    static class %s\n    {\n%s\n    }\n" % (cls, "\n".join(r))
use = lambda cls: set(re.findall(r"(?<![\w.])" + cls + r"\.(\w+)", code))
i = lambda n, v: "public const int %s = unchecked((int)%s);" % (n, v) if v.startswith("0x") else "public const int %s = %s;" % (n, v)
g = lambda n, v: 'public const string %s = "\\u%s";' % (n, v.rjust(4, "0"))
s = "// Written by tools/gen_consts.py.\nnamespace ArtCore.Notepad\n{\n" + block("M", use("M"), msgs, i) + "\n" + block("C", use("C"), vals, i) + "\n" + block("Fa", use("Fa"), glyphs, g) + "\n" + block("FaB", use("FaB"), glyphs, g) + "}\n"
open(out, "w", encoding="utf-8").write(s)
if bad: sys.exit("unknown: " + ", ".join(bad))
