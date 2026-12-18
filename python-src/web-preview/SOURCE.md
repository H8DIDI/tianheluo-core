# 来源说明 · 模型网页预览漫游

- 灵感来源：
  - https://github.com/ThatOpen/web-ifc-viewer（MIT）：网页里看 BIM 模型、点构件看属性
  - https://github.com/STEMS-group/BIM-Game-RevitAddin（未声明许可证）：把 Revit 模型变成可以走动的场景
  - https://github.com/pascalorg/editor（MIT）：浏览器里的三维建筑查看与编辑
- 复用代码：否
- 说明：只借鉴「把模型放进浏览器、能转能走能点」的玩法。没有用 three.js / web-ifc / Unity，导出部分（三角化、坐标量化、单文件打包）和查看器（WebGL1 着色器、环绕 / 漫游相机、离屏拾取、剖切）都是天河落独立编写的。
- 本插件代码：天河落，MIT。
