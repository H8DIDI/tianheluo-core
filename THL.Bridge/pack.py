# -*- coding: utf-8 -*-
"""把连接器打成 Claude 桌面版扩展 dist/THL-AI.mcpb。用法：python THL.Bridge/pack.py <thl-bridge.exe>"""
import json, os, re, sys, zipfile

here = os.path.dirname(os.path.abspath(__file__))
exe = sys.argv[1]
with open(os.path.join(here, 'mcpb', 'manifest.json'), encoding='utf-8') as f:
    manifest = json.load(f)
with open(os.path.join(here, 'Cargo.toml'), encoding='utf-8') as f:
    manifest['version'] = re.search(r'^version = "([^"]+)"', f.read(), re.M).group(1)
os.makedirs(os.path.join(here, 'dist'), exist_ok=True)
out = os.path.join(here, 'dist', 'THL-AI.mcpb')
with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as z:
    z.writestr('manifest.json', json.dumps(manifest, ensure_ascii=False, indent=2))
    z.write(exe, 'server/thl-bridge.exe')
print(out)
