# 来源说明 · 图纸验版二维码

- 灵感来源：https://github.com/GonzaloJL/BIMTools-RevitVerify
- 来源许可证：MIT
- 复用代码：否
- 说明：借鉴「图纸上印二维码，扫码对比最新版本清单判断是否过期」的思路。原项目是 C# 外接程序 + Google 表格 + 网页；这里改成 Python 插件，二维码编码器按 ISO/IEC 18004 独立实现（字节模式、纠错等级 M），验版页和比对接口放在天河落官网（/verify、/api/verify），清单可以用插件导出的 CSV。
- 本插件代码：天河落，MIT。
