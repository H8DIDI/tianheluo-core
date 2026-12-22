# 三维模型导入

把 OBJ、STL 网格模型导进 Revit，变成可以归类别、能出图的构件。
单位、哪个轴朝上都能选，放在你点的位置；OBJ 的颜色转成 Revit 材质，按部件分成多个构件。
适合家具、雕塑、设备、扫描件等。SketchUp、Rhino、3ds Max 先导出 OBJ 再用。

## 怎么用
1. 选 OBJ 或 STL 文件。
2. 对照尺寸选单位、朝上的轴、归到哪个类别。
3. 点一个位置放下。

## 会修改什么
在项目里新建三维构件（DirectShape）和对应颜色的材质。

## 已知限制
- 尚未在真实 Revit 里实测（状态：试用）。请先在模型副本上试，有问题把弹窗或 `%APPDATA%\Tianheluo\logs\mesh-import.log` 发回来。

来源与许可见 [SOURCE.md](SOURCE.md)。
