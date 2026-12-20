# 来源说明 · GIM 转族

- 需求：2026-12 天河落插件需求问卷「电网 GIM 转 rfa」。
- GIM 格式知识（文件头后的 7z/zip 包、CBM→DEV→PHM→MOD/STL 层级、各块 TRANSFORMMATRIXn 归属、列主序矩阵、变电 MOD XML 图元参数含义）
  参考 [xyzbety/gim3](https://github.com/xyzbety/gim3)（MIT License，Copyright (c) 2026 bamboosjtu）中
  tools/gim_blender/assets/scripts/extract_gim.py 与 packages/gim-sdk 的解析思路，由天河落用 IronPython 改写，并按 Revit API 重新实现建模。
- 依照 MIT 许可保留上述版权声明。本插件代码：天河落，MIT。
