# -*- coding: utf-8 -*-
"""族的自动分类：先看 Revit 族类别（从 .rfa 里读出来的，最准），再看族名关键字。
结果是「专业」一级分类；Revit 族类别本身作为二级筛选。管理员在后台改过的不会被自动分类覆盖。
"""

DEFAULT_DISCIPLINES = [u"建筑", u"结构", u"给排水", u"暖通", u"电气", u"机电管综", u"市政", u"景观场地",
                       u"通用族", u"源模型", u"其他"]

# Revit 族类别（中英文名）→ 专业。管件、管道附件这类给排水和暖通都用的，先归机电管综，再看关键字细分。
CATEGORY_MAP = {
    u"建筑": [u"门", u"窗", u"家具", u"家具系统", u"橱柜", u"幕墙嵌板", u"幕墙竖梃", u"栏杆扶手", u"扶手", u"支座",
             u"楼梯", u"坡道", u"专用设备", u"停车场", u"屋顶", u"天花板", u"墙", u"楼板", u"体量", u"轮廓",
             u"Doors", u"Windows", u"Furniture", u"Furniture Systems", u"Casework", u"Curtain Panels",
             u"Curtain Wall Mullions", u"Railings", u"Specialty Equipment", u"Parking", u"Mass", u"Profiles"],
    u"结构": [u"结构柱", u"结构框架", u"结构基础", u"结构连接", u"结构加强板", u"结构钢筋网", u"钢筋形状", u"结构桁架",
             u"Structural Columns", u"Structural Framing", u"Structural Foundations", u"Structural Connections",
             u"Structural Stiffeners", u"Structural Trusses"],
    u"给排水": [u"卫浴装置", u"喷头", u"给排水装置", u"Plumbing Fixtures", u"Sprinklers"],
    u"暖通": [u"风管附件", u"风管管件", u"风道末端", u"机械设备", u"Duct Accessories", u"Duct Fittings",
             u"Air Terminals", u"Mechanical Equipment"],
    u"电气": [u"照明设备", u"照明装置", u"电气装置", u"电气设备", u"通讯设备", u"数据设备", u"火警设备", u"安全设备",
             u"护理呼叫设备", u"电话设备", u"电缆桥架配件", u"线管配件", u"Lighting Fixtures", u"Lighting Devices",
             u"Electrical Fixtures", u"Electrical Equipment", u"Communication Devices", u"Data Devices",
             u"Fire Alarm Devices", u"Security Devices", u"Nurse Call Devices", u"Telephone Devices",
             u"Cable Tray Fittings", u"Conduit Fittings"],
    u"机电管综": [u"管件", u"管道附件", u"Pipe Fittings", u"Pipe Accessories"],
    u"景观场地": [u"植物", u"环境", u"场地", u"Planting", u"Entourage", u"Site"],
    u"通用族": [u"常规模型", u"详图项目", u"Generic Models", u"Detail Items"],
}

# 族名 / 类别名里的关键字 → 专业（从上往下，先命中先算）。
KEYWORD_RULES = [
    (u"市政", [u"检查井", u"雨水井", u"污水井", u"电力井", u"通信井", u"井盖", u"排管", u"道路", u"桥梁", u"隧道",
              u"路灯", u"市政", u"管廊", u"雨水口", u"化粪池", u"隔油池"]),
    (u"给排水", [u"给水", u"排水", u"污水", u"雨水", u"喷淋", u"喷头", u"消火栓", u"消防栓", u"地漏", u"卫生", u"洁具",
               u"马桶", u"坐便", u"蹲便", u"洗脸", u"台盆", u"小便", u"水箱", u"水表", u"水泵", u"热水器"]),
    (u"暖通", [u"风管", u"风口", u"风阀", u"风机", u"空调", u"新风", u"排烟", u"散热", u"暖通", u"冷却塔", u"冷水机",
              u"锅炉", u"盘管", u"多联机", u"VRV", u"AHU", u"FCU"]),
    (u"电气", [u"灯", u"照明", u"插座", u"开关", u"配电", u"电箱", u"桥架", u"线槽", u"探测器", u"烟感", u"温感",
              u"广播", u"摄像", u"监控", u"弱电", u"强电", u"变压器", u"电缆", u"应急", u"疏散", u"消防广播"]),
    (u"结构", [u"结构", u"钢梁", u"钢柱", u"混凝土柱", u"桩", u"承台", u"基础", u"钢筋", u"预埋件", u"牛腿", u"埋件"]),
    (u"建筑", [u"门", u"窗", u"幕墙", u"栏杆", u"楼梯", u"家具", u"桌", u"椅", u"柜", u"床", u"沙发", u"百叶"]),
    (u"景观场地", [u"树", u"植物", u"花", u"草", u"景观", u"人物", u"车", u"汽车", u"围墙"]),
    (u"机电管综", [u"管件", u"阀门", u"弯头", u"三通", u"法兰", u"支吊架", u"吊架", u"管道"]),
]

# 这些类别各专业都在用（机械设备里有水泵也有风机），先看族名关键字，认不出再按类别归。
AMBIGUOUS_CATS = (u"管件", u"管道附件", u"Pipe Fittings", u"Pipe Accessories", u"机械设备", u"Mechanical Equipment",
                  u"专用设备", u"Specialty Equipment", u"常规模型", u"Generic Models", u"详图项目", u"Detail Items")

SOURCE_EXTS = (u".skp", u".3dm", u".obj", u".fbx", u".stl", u".dae", u".3ds")
REVIT_EXTS = (u".rfa", u".rvt", u".rte", u".rft")
ALLOWED_EXTS = REVIT_EXTS + SOURCE_EXTS + (u".zip", u".dwg", u".ifc")


def _lookup_category(revit_cat):
    if not revit_cat:
        return None
    rc = revit_cat.strip()
    for disc, cats in CATEGORY_MAP.items():
        if rc in cats:
            return disc
    return None


def _keyword(text, rules):
    low = (text or u"").lower()
    for disc, kws in rules:
        for kw in kws:
            if kw.lower() in low:
                return disc, kw
    return None, None


def classify(name, revit_cat=u"", ext=u"", hint=u"", rules=None, disciplines=None):
    """→ (专业, 理由)。
    hint：上传者自己选的分类（网页下拉框 / 插件猜的），在列表里且不是「通用族/其他」时优先用。
    rules：后台自定义的关键字规则 [(专业, [关键字...])]，排在内置规则前面。"""
    disciplines = disciplines or DEFAULT_DISCIPLINES
    ext = (ext or u"").lower()
    if ext in SOURCE_EXTS:
        return u"源模型", u"SU / 犀牛 / 3D 源文件，需要用插件转成族"
    if hint and hint in disciplines and hint not in (u"通用族", u"其他", u"源模型"):
        return hint, u"上传者选择"
    allrules = list(rules or []) + KEYWORD_RULES
    by_cat = _lookup_category(revit_cat)
    if by_cat and (revit_cat or u"").strip() not in AMBIGUOUS_CATS:
        return by_cat, u"族类别「%s」" % revit_cat
    disc, kw = _keyword(name, allrules)
    if disc:
        return disc, u"名称含「%s」" % kw
    if by_cat:
        return by_cat, u"族类别「%s」" % revit_cat
    disc, kw = _keyword(revit_cat, allrules)
    if disc:
        return disc, u"类别含「%s」" % kw
    if hint and hint in disciplines:
        return hint, u"上传者选择"
    return u"通用族", u"未识别，归入通用族"
