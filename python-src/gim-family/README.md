# GIM 转族（gim-family）

1. 选 .gim 文件：插件在文件头后找 7z 或 zip 数据包；zip 直接解，7z 依次尝试 7-Zip、WinRAR、Bandizip、Windows 自带 tar。都没有就提示手动解压后选文件夹。
2. 从 project.cbm 往下找所有设备放置（OBJECTMODELPOINTER → DEV），没有 project.cbm 就列出全部 DEV。
3. 每种设备存一个族：沿 DEV（SOLIDMODELn / SUBDEVICEn）→ PHM（SOLIDS / SOLIDMODELS）→ MOD/STL 累乘矩阵，单位 mm。
   - MOD（XML）：Cuboid、Cylinder、TruncatedCone、EccentricTruncatedCone、Sphere、OffsetRectangularTable、StretchedBody、Boolean。
   - STL：二进制/ASCII，建成网格（DirectShape）。
   - 实体用 FreeFormElement 放进族，颜色生成「GIM_R_G_B」材质。
4. 整站导入：按 CBM 放置矩阵在当前项目建 DirectShape（常规模型），注释写 GIM 分类和来源 DEV。

族样板默认找「公制常规模型.rft」，找不到让你选；族类别可选常规模型、电气设备、机械设备、结构框架。
