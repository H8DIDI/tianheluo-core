# 天河落族库服务端（zu.tianheluo.com）

只用 Python 标准库（3.8+，服务器上 3.14 也行），一个进程 + 一个 SQLite 文件，前面用 Caddy 做 HTTPS。

## 能做什么
- **上传**：网页可多选文件；Revit 插件「项目族一键上传」批量传；`python3 app.py import <文件夹>` 服务器上整批导入。同一个文件（SHA256 相同）只存一份。
- **不开 Revit 读族信息**：从 .rfa/.rvt/.rte/.rft 里直接读出保存版本（BasicFileInfo）、族类别和 OmniClass、每个类型的参数值（PartAtom）、预览图（RevitPreview4.0）。见 `rfa_info.py`。
- **自动分类**：先按 Revit 族类别（照明设备→电气、卫浴装置→给排水、风道末端→暖通…），管件/机械设备/常规模型这类各专业都用的再看族名关键字（检查井→市政、水泵→给排水…）。见 `classify.py`。SU/犀牛/OBJ 等源模型归「源模型」。
- **后台手动分类**：`/admin`（密码 = 环境变量 `ZU_ADMIN_PASSWORD`）。勾选批量改专业 / Revit 类别 / 标签、公开 / 隐藏 / 删除；单条编辑；「分类与规则设置」里改专业列表、加自定义关键字规则、一键按新规则重新分类（手动改过的不动）。
- **版本筛选**：每个族标「2020+」这种版本徽章；网页和接口都能按「我的 Revit 版本能打开的」筛。
- **开放接口**：`/api`（列表、详情、分类计数），Revit 插件「云族库搜索载入」用它。

## 部署（Oracle Cloud / 任意 Linux）
```bash
sudo useradd -r -m -d /var/lib/zu zu || true
sudo mkdir -p /opt/zu && sudo cp app.py classify.py multipart.py rfa_info.py /opt/zu/
sudo cp zu.service /etc/systemd/system/zu.service
sudo systemctl edit zu      # 写入 [Service] Environment=ZU_ADMIN_PASSWORD=你的后台密码
sudo systemctl daemon-reload && sudo systemctl enable --now zu
curl -s http://127.0.0.1:8090/healthz    # 返回 ok
```
Caddy（/etc/caddy/Caddyfile）里 zu.tianheluo.com 那一段换成 `Caddyfile.snippet` 的内容，然后 `sudo systemctl reload caddy`。

旧的简易站如果有已上传的文件，停掉旧进程后执行
`sudo -u zu ZU_DATA=/var/lib/zu python3 /opt/zu/app.py import <旧文件目录>` 导入。

## 环境变量
| 变量 | 默认 | 说明 |
|---|---|---|
| ZU_DATA | ./data | 数据目录：files/、thumbs/、zu.db、secret.key |
| ZU_HOST / ZU_PORT | 127.0.0.1 / 8090 | 只监听本机，由 Caddy 转发 |
| ZU_ADMIN_PASSWORD | 空 | 后台密码；不设后台关闭 |
| ZU_MAX_MB | 200 | 单文件上限（Caddy 的 max_size 要比它大一点） |
| ZU_UPLOADS_PER_HOUR | 200 | 每个 IP 每小时最多上传几个文件 |
| ZU_REVIEW | 0 | 设 1：新上传先「待审核」，后台公开后才显示 |

## 维护命令
- `python3 app.py reclassify`：按当前规则重新自动分类
- `python3 app.py rescan`：重新读所有 Revit 文件的版本/参数/预览图（升级 rfa_info.py 后用）
- 备份：整个 `ZU_DATA` 目录（SQLite 用 `sqlite3 zu.db ".backup zu.bak"` 热备份）

## 测试
`python tests/test_zu_server.py`（仓库根目录，起本地服务端走一遍上传、去重、筛选、后台、转义、限流）。
