# Xbox下载助手
[English](https://github.com/skydevil88/XboxDownload/blob/master/README-EN.md)

Target Framework: .NET 10.0, Avalonia 12

> Docker 无界面版（网页配置，适合 NAS / 软路由 7×24 常开）：见下文「4.Docker 无界面版」，详细说明见 [README-Docker.md](README-Docker.md)

获取微软商店应用游戏下载链接
---
![图0](images/Store.gif)
网页版商店：https://xbox.skydevil.xyz

使用PC下载Xbox主机游戏：https://www.bilibili.com/video/BV1CN4y197Js

一键解决EA下载速度慢：https://www.bilibili.com/video/BV1KC4y1i7ZK

使用说明
---
Xbox主机是根据使用者IP分配游戏下载域名，国内IP使用assets1.xboxlive.cn，有国内CDN服务器，下载速度快（冷门游戏没有缓存除外）。国外IP使用assets1.xboxlive.com，没有国内CDN服务器，需要连接到国外，下载速度慢。国内用户使用了加速器或者代理软件，会被微软判断为国外用户并被分配使用com下载域名。


本软件提速原理，把 Xbox 下载链接 assets1.xboxlive.com 跳转到 assets1.xboxlive.cn 上（注1），锁定在国内服务器下载，解决使用国际域名下载速度过慢问题，并且能同时支持 PC 微软商店、 PS、 NS、 EA、 战网国际服、 Epic、 育碧、 Riot Games、 Rockstar Games 等游戏下载加速。

**注1：该跳转功能仅在界面语言为简体中文时启用。**

下载链接
```
Github: https://github.com/skydevil88/XboxDownload/releases
百度网盘: https://pan.baidu.com/s/1ZqBvWjpGYZXBL8WaitMLCQ?pwd=q3cp 提取码：q3cp
源码：https://github.com/skydevil88/XboxDownload
```
![图1](images/Consoles1.png)

1.使用设置（Nintendo Switch、PlayStation 使用方法同理）
---
Xbox正在下载，请先暂停，完成设置后再继续。

一、启动下载助手，选中测速-导入IP，找你家附近IP测试速度（可以使用搜索位置功能），右键使用指定IP。

![图2](images/SpeedTest.png)

二、本机IP选择跟Xbox同一IP段，一般是192.168.x.x，我这里是192.168.50.5，请自行判断选择。确认勾选 1.DNS 服务，2.HTTP(S) 服务 这两项，然后点击 开始监听。

![图3](images/Listening.png)


三、打开XBOX 设置->常规->网络设置->高级设置->DNS 设置->手动 把 主DNS 设为PC电脑IP（Xbox下载助手左下角 本机IP），辅助DNS留空。(PC Xbox App 用户此步骤省略)

![图4](images/Consoles2.png)

注意，如果你的Xbox正在使用IPv6联网， 需要在路由器中关闭IPv6功能。

![图5](images/Consoles3.png)

现在可以开始愉快地下载了。

下载完成后记得把Xbox DNS改回自动获取，否则Xbox下载助手关闭后没法联网。


其它问题：

一、	没有日志，第一种情况本机IP没有选择正确，请重新选择；第二种情况被电脑网络防火墙阻止，请关闭电脑网络防火墙，还有各种电脑管家之类软件。

二、	检测端口被占用，通常按是强制结束就能正常启动，不能结束可以用命令“netstat -an”查看占用端口程序，如何停止请自行上网搜索。

三、	Xbox通过电脑WiFi热点连接网络需要以下设置，1、监听IP选择“任意IP”，2、取消启用DNS 服务，4、取消设置本机 DNS。

Xbox主机DNS可以不用设置，直接自动获取。

![图6](images/Hotspot.png)


2.PC下载回传（PC XGP、PlayStation、EA同样适用）
---
有两种方法回传Xbox，首先使用下载助手监听到游戏下载地址（勾选显示下载链接），暂停下载，右键复制下载地址，然后使用PC下载工具把文件下载回来。

PC XGP游戏也可以用此方法监听到下载地址，然后使用下载工具下载，完成后在 工具->安装微软商店游戏和应用 中安装。

![图7](images/Gamelink.png)

方法一：本地上传

把本地上传文件夹指向下载文件夹位置，勾选本地上传后启动监听，Xbox重新下载，就可以直接从PC上传Xbox。

![图8](images/LocalUpload.png)

方法二：硬盘导入

Xbox外置移动硬盘接到PC上，然后在下载助手转换成PC模式，可能需要关闭杀毒软件，接着把下载游戏文件复制进去重命名为Content ID（也可以直接把游戏下载到移动硬盘根目录，省去复制这一步），完成后转换回Xbox模式。把刚才Xbox暂停下载的游戏删除，外置移动硬盘接回Xbox，开机联网（必须联网），设置-系统-存储，选择移动硬盘，把游戏移动到内部硬盘。注意不要在移动硬盘中启动游戏，否则游戏会重新下载，应用不支持硬盘方法导入。

重命名Content ID方法：硬盘-文件信息-本地文件-浏览，选择文件，然后点击重命名本地文件。

![图9](images/Storage1.png)

![图10](images/Storage2.png)

![图11](images/Storage3.png)


3.不想开电脑下载
---
OpenWrt 安装 Lighttpd 或者 Nginx，使用URL重写跳转国内CDN服务器加速下载
https://github.com/skydevil88/XboxDownload/blob/master/README_OpenWrt.md


其它路由器如果支持改Hosts，可以分别把 com 和cn 下载域名测速后找出最快IP写进Hosts 中，不管Xbox使用那个域名下载都能加速。

CN域名（可以使用Akamai IP，对于CDN没有缓存的老游戏、冷门游戏可能效果更佳）
```
#第一组，主下载域名（PC主机共用）
address=/assets1.xboxlive.cn/cn IP 或者 Akamai IP
address=/assets2.xboxlive.cn/cn IP 或者 Akamai IP
address=/d1.xboxlive.cn/cn IP 或者 Akamai IP
address=/d2.xboxlive.cn/cn IP 或者 Akamai IP

#第二组，XboxOne部分老游戏下载域名，PC、主机新游戏都不再使用此域名。
address=/dlassets.xboxlive.cn/cn IP 或者 Akamai IP
address=/dlassets2.xboxlive.cn/cn IP 或者 Akamai IP

#第三组，应用和部分PC游戏使用此域名下载
#Xbox APP提示“此游戏不支持安装到特定文件夹。它将与其他Windows应用一起安装。”, 这些都是使用应用下载域名
address=/dl.delivery.mp.microsoft.com/cn IP 或者 Akamai IP
address=/tlu.dl.delivery.mp.microsoft.com /cn IP 或者 Akamai IP
```
COM域名（不能使用cn IP）
```
address=/assets1.xboxlive.com/Akamai IP
address=/assets2.xboxlive.com/Akamai IP
address=/xvcf1.xboxlive.com/Akamai IP
address=/xvcf2.xboxlive.com/Akamai IP
address=/d1.xboxlive.com/Akamai IP
address=/d2.xboxlive.com/Akamai IP
address=/dlassets.xboxlive.com/Akamai IP
address=/dlassets2.xboxlive.com/Akamai IP
```

4.Docker 无界面版（NAS / 软路由 7×24 常开）
---
桌面版需要开一个 Windows 窗口，如果想长期给 Xbox / PS / Switch / PC 加速，可以只跑 Docker 里的**无界面版**：内置 DNS 与 HTTP 跳转服务，容器启动即自动接管，所有配置都在浏览器里完成，适合 NAS、软路由、小主机常开。

- 网页配置：`http://<容器IP>:8080`
- 镜像：多阶段构建 + 自包含单文件，约 **35–45 MB**，支持 amd64 / arm64
- 配置持久化：`/config/config.json`，挂载出来即可备份迁移
- 端口：`53/udp`（DNS）、`80/tcp`（HTTP 跳转）、`8080/tcp`（网页）

功能：DNS 接管（按规则应答 Xbox / 微软商店 / PS / NS / EA / 战网域名）、`*.xboxlive.com` 302 跳转到国内 `*.xboxlive.cn`、直连 CDN IP 模式、自定义 hosts、下载链接捕获、本地回传、运行日志、网页访问密码。

> 桌面版的商店搜索、测速、硬盘转换、USB 监听、自动修改本机 DNS、HTTPS 中间人等功能没有搬过来，完整差异见 [README-Docker.md](README-Docker.md)。

### 快速开始（macvlan，推荐）

macvlan 让容器在局域网里拿到**独立 IP**，53/80 都归它，不和 NAS 的网页、dnsmasq 抢端口。

```bash
ip -4 addr show            # 查局域网网卡，如 enp1s0
ip route | grep default    # 查真实网关，如 192.168.1.1
```

`XboxDownload.Web/docker-compose.yml` 已内置 macvlan 网络，**不需要先 `docker network create`**，改文件顶部 5 个值（或在同目录建 `.env` 写同名变量）：

| 变量 | 说明 | 示例 |
|---|---|---|
| `PARENT_IFACE` | 接局域网的物理网卡 | `enp1s0` / `eth0` / `br-lan` |
| `LAN_SUBNET` | 局域网网段 | `192.168.1.0/24` |
| `LAN_GATEWAY` | 路由器网关，必须是 `ip route \| grep default` 显示的地址 | `192.168.1.1` |
| `IP_RANGE` | 留给容器的地址池（避开 DHCP 池） | `192.168.1.16/28` |
| `CONTAINER_IP` | 容器 IP，必须落在 `IP_RANGE` 内 | `192.168.1.20` |

```bash
cd XboxDownload.Web
docker compose up -d --build
```

然后同局域网手机/电脑打开 `http://192.168.1.20:8080`，把 Xbox 的**主 DNS 设为容器 IP、辅助 DNS 留空**，并在路由器关闭 IPv6 即可开始下载（PS / Switch / PC 同理）。

### 网络方案选择

| 方案 | 设备 DNS 填 | 端口冲突 | 宿主机访问网页 | 适用 |
|---|---|---|---|---|
| **macvlan**（推荐） | 容器 IP | 无 | 默认不行（用手机/PC 访问） | NAS / 软路由 / Linux 小主机 |
| host | 宿主机 LAN IP | 与宿主机共享 53/80 | 可以 | 宿主机没有 DNS/80 服务 |
| bridge + 端口映射 | 宿主机 LAN IP | 宿主 53/80 需空闲 | 可以 | Docker Desktop（Win/Mac） |

已有 macvlan 网络可把 compose 里的 `networks.lan` 改成 `external: true` 复用；想同时在宿主机打开网页，用「双网络」写法（macvlan + bridge）。

### 飞牛 fnOS 部署

飞牛网页端不支持新建 macvlan 网络，但支持在 compose 里直接定义（本项目已内置）：

1. `设置 → 系统设置 → SSH` 开启 SSH，用管理员账号登录
2. `ip -4 addr show` 确认网卡名（常见 `enp1s0`、`enp4s0`、`eth0`），填入 `PARENT_IFACE`
3. 把整个 `XboxDownload.Web` 目录传到 NAS，如 `/vol1/1000/docker/xboxdownload`
4. `cd /vol1/1000/docker/xboxdownload && docker compose up -d --build`
5. 手机/电脑打开 `http://<容器IP>:8080`

不想在 NAS 上编译，可以在 PC 上构建后导入镜像（飞牛 `Docker → 镜像 → 导入` 支持 tar）：

```bash
# PC 上执行（x86 NAS 用 linux/amd64，ARM NAS 用 linux/arm64）
docker build --platform linux/amd64 -t xboxdownload-web:latest .
docker save xboxdownload-web:latest -o xboxdownload-web.tar
```

导入后把 compose 里的 `build: .` 去掉、只保留 `image: xboxdownload-web:latest` 再启动。

> 注意：Linux 宿主机默认访问不到自己 macvlan 容器的网页（内核限制），在 NAS 本机打不开属正常，换一台设备访问。

### 更多说明

网页各配置项含义、验证是否生效、双网络与 macvlan shim 写法、常见问题排查、日志轮转与镜像体积，见 [README-Docker.md](README-Docker.md)。


关于
---
![About](images/About.png)
