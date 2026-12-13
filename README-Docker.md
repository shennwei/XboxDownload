# Xbox 下载助手 · Docker 无界面版

把桌面版「Xbox 下载助手」的**下载加速核心**拆成一个无界面服务，跑在 Docker 里，用浏览器完成所有配置。
适合 NAS、软路由、小主机 7×24 常开，Xbox / PS / Switch / PC 把 DNS 指过来即可。

- 网页配置：`http://<容器IP>:8080`
- 镜像：多阶段构建 + 自包含裁剪单文件，约 **35–45 MB**，支持 amd64 / arm64
- 配置持久化：`/config/config.json`（挂载出来即可备份迁移）

---

## 一、功能

| 功能 | 说明 |
|---|---|
| DNS 接管 | 内置 UDP DNS（默认 53），按规则应答 Xbox / 微软商店 / PS / NS / EA / 战网域名，其余转发上游 |
| HTTP 跳转 | 内置 HTTP（默认 80），把 `*.xboxlive.com` 302 到国内 `*.xboxlive.cn` |
| 直连模式 | 不占用 80 端口，DNS 直接返回你填的 CDN IP（相当于给设备改 hosts） |
| 自定义 hosts | 支持精确域名与 `*.example.com` 通配符，可为任意域名指定 IP |
| 下载链接捕获 | 自动记录 Xbox 请求过的下载路径，网页上一键复制 |
| 本地回传 | 挂载一个目录后，主机可按文件名/路径从 PC 直接读取游戏文件（支持 Range 断点） |
| 运行日志 | DNS 查询、302 跳转、错误信息实时查看 |
| 简单鉴权 | 可选网页访问密码（HTTP Basic） |

> 桌面版原有「商店搜索、测速、硬盘转换、USB 监听、自动修改本机 DNS、HTTPS 中间人/SNI 代理」等依赖 Windows 桌面环境的功能**没有**搬过来，见文末差异说明。

---

## 二、macvlan 快速开始（推荐）

macvlan 让容器在局域网里拥有**独立 IP**，53/80 都归它，不会和 NAS 的 Web 管理页、dnsmasq、systemd-resolved 抢端口。

### 1. 确认网络参数

```bash
ip -4 addr show            # 找局域网 IP 对应的网卡，如 enp1s0
ip route | grep default    # 网关，如 192.168.1.1
```

### 2. 修改 compose 并启动

`docker-compose.yml` 已经内置 macvlan 网络，**不需要先执行 `docker network create`**。改文件顶部的 5 个值（或同目录建 `.env` 写同名变量）：

| 变量 | 说明 | 示例 |
|---|---|---|
| `PARENT_IFACE` | 接局域网的物理网卡 | `enp1s0` / `eth0` / `br-lan` / `ovs_eth0` |
| `LAN_SUBNET` | 局域网网段 | `192.168.1.0/24` |
| `LAN_GATEWAY` | 路由器网关，必须是 `ip route \| grep default` 显示的地址（不一定是 `.1`） | `192.168.1.1` |
| `IP_RANGE` | 留给容器的地址池（避开 DHCP 池） | `192.168.1.16/28` |
| `CONTAINER_IP` | 容器 IP，必须落在 `IP_RANGE` 内 | `192.168.1.20` |

```bash
cd XboxDownload.Web
docker compose up -d --build
```

> 用 `.env` 更省事：
> ```
> PARENT_IFACE=enp1s0
> LAN_SUBNET=192.168.1.0/24
> LAN_GATEWAY=192.168.1.1
> IP_RANGE=192.168.1.16/28
> CONTAINER_IP=192.168.1.20
> ```

### 3. 打开网页

在**同一局域网的手机或电脑**上打开：

```
http://192.168.1.20:8080
```

> 注意：Linux 宿主机默认访问不到自己 macvlan 容器（内核限制），所以在 NAS 本机上打不开是正常的，换一台设备访问。想在宿主机访问见「双网络」一节。

### 4. 设置设备 DNS

Xbox：`设置 → 常规 → 网络设置 → 高级设置 → DNS 设置 → 手动`

- **主 DNS**：`192.168.1.20`（你的容器 IP）
- **辅助 DNS**：留空
- 路由器里**关闭 IPv6**（或在网页「高级设置」勾选“丢弃所有 AAAA 查询”，默认已开启）

PS / Switch / PC（Xbox App、微软商店）同理：网络设置里把 DNS 手动改成容器 IP。

改完重启主机或重新应用网络设置，再开始下载即可。网页「运行状态」页会显示应该填哪个 IP。

### 5. 可选：复用已有的 macvlan 网络

如果你之前已经用 `docker network create` 建过 macvlan 网络，把 compose 底部的 `networks.lan` 改为：

```yaml
networks:
  lan:
    external: true
    name: macvlan_lan
```

创建命令：

```bash
docker network create -d macvlan \
  --subnet=192.168.1.0/24 \
  --gateway=192.168.1.1 \
  --ip-range=192.168.1.16/28 \
  --opt parent=eth0 \
  macvlan_lan
```

不用 compose 直接 run：

```bash
docker build -t xboxdownload-web .
docker run -d --name xboxdownload --restart unless-stopped \
  --network macvlan_lan --ip 192.168.1.20 \
  -v "$PWD/config:/config" \
  -e TZ=Asia/Shanghai \
  xboxdownload-web:latest
```

### 6. 飞牛 fnOS 部署

飞牛的 Docker 网页端**不支持新建 macvlan 网络**，但支持 compose 里直接定义（本项目已内置），按上面步骤即可。飞牛上具体操作：

1. 开启 SSH：`设置 → 系统设置 → SSH`，用管理员账号登录。
2. 确认网卡名：`ip -4 addr show`（飞牛常见 `enp1s0`、`enp4s0`、`eth0`），填入 compose 的 `PARENT_IFACE`。
3. 把整个 `XboxDownload.Web` 目录放到飞牛，例如 `/vol1/1000/docker/xboxdownload`（文件管理上传或 `scp -r`）。
4. 在 SSH 中启动：

```bash
cd /vol1/1000/docker/xboxdownload
docker compose up -d --build
```

5. 手机/电脑打开 `http://<容器IP>:8080`，Xbox 的 DNS 填这个 IP。

**不想在飞牛上编译？** 在 PC 上构建好再导入镜像（飞牛 `Docker → 镜像 → 导入` 支持 tar）：

```bash
# PC 上执行（x86 NAS 用 linux/amd64；ARM NAS 用 linux/arm64）
docker build --platform linux/amd64 -t xboxdownload-web:latest .
docker save xboxdownload-web:latest -o xboxdownload-web.tar
```

把 tar 传到飞牛并导入，compose 里去掉 `build: .` 只保留 `image: xboxdownload-web:latest`，再启动即可。

飞牛注意事项：

- 飞牛本机浏览器打不开 macvlan 容器的网页是正常现象，换手机/电脑访问。
- 飞牛网页端新建 Compose 项目时只能看到当前用户目录，路径容易踩坑；用 SSH + 绝对路径最稳。
- 网卡是 bond 就填 bond 名；WiFi 网卡不支持 macvlan。
- 容器在独立 IP 上，不会和飞牛自身的 80/53 端口冲突。

---

## 三、网络方案对比

| 方案 | 设备 DNS 填 | 端口冲突 | 宿主机访问网页 | 适用 |
|---|---|---|---|---|
| **macvlan**（推荐） | 容器 IP | 无 | 默认不行（用手机/PC 访问） | NAS / 软路由 / Linux 小主机 |
| host | 宿主机 LAN IP | 与宿主机共享 53/80 | 可以 | 宿主机没有 DNS/80 服务 |
| bridge + 端口映射 | 宿主机 LAN IP | 宿主 53/80 需空闲 | 可以 | Docker Desktop（Win/Mac） |

### 双网络：既能独立 IP，又能在宿主机打开网页

给容器同时接入 macvlan 和普通 bridge，网页端口只发布在宿主机上：

```yaml
services:
  xboxdownload:
    build: .
    image: xboxdownload-web:latest
    container_name: xboxdownload
    restart: unless-stopped
    environment:
      - TZ=Asia/Shanghai
    volumes:
      - ./config:/config
    networks:
      lan:
        ipv4_address: 192.168.1.20
      mgmt:
    ports:
      - "8080:8080"

networks:
  lan:
    driver: macvlan
    driver_opts:
      parent: ${PARENT_IFACE:-eth0}
    ipam:
      config:
        - subnet: ${LAN_SUBNET:-192.168.1.0/24}
          gateway: ${LAN_GATEWAY:-192.168.1.1}
          ip_range: ${IP_RANGE:-192.168.1.16/28}
  mgmt:
    driver: bridge
```

这样 Xbox 用 `192.168.1.20`，宿主机用 `http://127.0.0.1:8080`。飞牛上用这个写法也无需预先建网络。

### 宿主机访问 macvlan：macvlan shim（可选）

```bash
sudo ip link add mac0 link eth0 type macvlan mode bridge
sudo ip addr add 192.168.1.21/32 dev mac0
sudo ip link set mac0 up
sudo ip route add 192.168.1.20/32 dev mac0
```

重启后失效，需要持久化可写入 systemd 或 NAS 开机脚本。

### bridge 模式注意

如果你的 Docker 只能用 bridge：

- 网页里「加速配置 → 跳转 IP」**必须手动填宿主机的局域网 IP**（不能留空，否则会填成容器内部 172.x 地址，Xbox 无法连接）；
- 发布端口：`-p 53:53/udp -p 80:80 -p 8080:8080`；
- 宿主机防火墙要放行 53/udp、80/tcp。

---

## 四、网页配置说明

### 加速配置

| 项 | 说明 |
|---|---|
| 加速模式 | `HTTP 跳转`：把 Xbox COM 域名指到本机，再由 80 端口 302 到 CN 域名（推荐）。`直连 CDN IP`：DNS 直接返回 CDN IP，不依赖 80 |
| 跳转 IP | 留空 = 自动使用客户端访问到的本机地址（macvlan 下就是容器 IP）；bridge 模式请手动填宿主机 IP |
| Xbox 全球 CDN IP | 仅直连模式使用，填 Akamai / 国内可用 IP，多个用逗号分隔 |
| Xbox 国内 CDN IP | 留空 = 走上游解析；填写后 `assets*.xboxlive.cn` 等固定应答该 IP |
| 微软商店 / PS / NS / EA / 战网 | 留空 = 不接管；填写 = 对应域名直接解析为该 IP（相当于 hosts） |

### 高级设置

- **上游 DNS**：留空自动读取容器 `/etc/resolv.conf`；建议明确填 `223.5.5.5,119.29.29.29`
- **自定义 hosts**：每行 `IP 域名 [域名...]`，支持 `*.example.com`，`#` 后为注释
- **本地回传目录**：容器内路径（如 `/upload`），配合 compose 挂载使用
- **丢弃所有 AAAA 查询**：默认开启，避免设备走 IPv6 绕过加速
- **网页访问密码**：设置后浏览器会弹出登录框（用户名随意，密码对应）

保存后立即生效（DNS/HTTP 自动重启）。**网页端口**修改后需要重启容器。

---

## 五、验证是否生效

在局域网内另一台电脑上：

```bash
# 跳转模式：应返回容器 IP
nslookup assets1.xboxlive.com 192.168.1.20

# HTTP 是否可达：应返回 302 / 404
curl -I http://192.168.1.20/
```

- 网页「运行日志」能看到 Xbox 的 DNS 查询和 `HTTP 302` 记录。
- 「下载链接」页出现地址，说明 Xbox 已经通过本服务下载。
- 速度仍慢：先确认 Xbox 辅助 DNS 为空、IPv6 已关闭。

---

## 六、常见问题

| 现象 | 处理 |
|---|---|
| 宿主机打不开网页 | macvlan 限制，换手机/电脑访问；或使用「双网络」方案 |
| 设备 DNS 无响应 | 确认设备和容器同网段；关闭路由器 AP 隔离；`docker logs xboxdownload` 看 53 是否监听成功 |
| 改了网页端口后容器 unhealthy | 健康检查固定探 8080，重启容器前改回，或同步修改 Dockerfile 的 HEALTHCHECK |
| 下载没加速、速度不变 | 辅助 DNS 未留空 / IPv6 未关 / 80 不可达 / 跳转 IP 填错 |
| 302 后下载不动 | 上游 DNS 有问题，把上游改成 `223.5.5.5` 再试 |
| 容器上不了网 | macvlan 的 parent 不支持多 MAC（部分 WiFi、OpenWrt WiFi）→ 换有线网卡，或改用 `ipvlan` |
| 群晖 macvlan 不通 | parent 试 `ovs_eth0`（DSM 开启 Open vSwitch 时）或 `eth0` |
| 端口 53 被占 | macvlan 下不会冲突；host/bridge 模式需先停掉 dnsmasq/systemd-resolved 等 |
| 创建网络报 `invalid subinterface vlan name enp1s0` | 这个报错是假象：Docker 没找到叫 `enp1s0` 的网卡，才把它当成 VLAN 子接口去解析。用 `ip -br addr` / `ip route get 223.5.5.5` 查真实网卡名（fnOS 常见 `enp2s0`、`eno1`、`bond0`、`br0`、`ovs_eth0`），填到 `parent` |
| 日志反复出现“上游 DNS 无响应” | 容器出不了公网，多半是 macvlan 的 `gateway` 填错。核对 `ip route \| grep default` 的真实网关（可能不是 `.1`）后重建网络：`docker compose down` → `docker network rm xboxdownload_lan` → `up -d` |

### 日志与磁盘占用

- **网页日志有上限**：内存里最多保留 2000 条，接口每次最多返回 300 条；下载链接最多 500 条。重启容器即清空。
- **`docker logs` 默认无限增长**：程序会同时把日志写到 stdout。compose 里已加轮转：

```yaml
    logging:
      driver: json-file
      options:
        max-size: "10m"
        max-file: "3"
```

最多约 30 MB，超出自动删旧文件。已有部署加上这段后执行 `docker compose up -d` 重建容器即可生效。

- 查看当前日志占用：

```bash
du -sh /var/lib/docker/containers/*/*-json.log | sort -h | tail
```

- 不想记太多：网页「高级设置」取消勾选“记录运行日志”，查询/跳转日志就不再写入，只保留启动和错误信息。


---

## 七、镜像与体积

- 构建：`mcr.microsoft.com/dotnet/sdk:10.0-alpine`
- 运行：`mcr.microsoft.com/dotnet/runtime-deps:10.0-alpine` + 自包含裁剪单文件
- 不依赖 ASP.NET Core、不依赖 Avalonia，运行时只有 BCL
- 预估体积 **35–45 MB**（含 tzdata）
- 多架构：

```bash
docker buildx build --platform linux/amd64,linux/arm64 \
  -t yourname/xboxdownload-web:latest --push .
```

想再小可以改成 NativeAOT（约 15–20 MB），但需要额外 clang 构建依赖，默认不启用。

---

## 八、与桌面版的差异

**已实现**

- DNS 接管与规则映射、HTTP 302 跳转、自定义 hosts、下载链接捕获、本地回传、日志、网页配置

**未实现（依赖 Windows 桌面环境或需要交互）**

- 自动修改本机 DNS、Windows 防火墙、托盘/开机自启
- HTTPS 中间人证书、SNI 代理（PS/NS/EA 部分 HTTPS 场景在桌面版靠这个；本版走“DNS 直连 CDN IP”方案，效果等同改 hosts）
- 商店搜索、比价、测速、硬盘 MBR 转换、USB 监听、DoH
- 桌面版的“一键开始监听”变成了容器启动即自动运行

---

## 九、目录与备份

```
XboxDownload.Web/
├── Dockerfile
├── docker-compose.yml
├── XboxDownload.Web.csproj
├── Program.cs / DnsService.cs / HttpService.cs / WebServer.cs ...
├── Dns/                 # DNS 报文编解码
└── wwwroot/             # 内嵌网页（index.html / app.js / style.css）
```

- 配置：`./config/config.json`，直接备份这个目录即可。
- 升级镜像后配置保留，无需重新填写。

---

## 十、不通过 Docker 直接运行（调试用）

需要 .NET 10 SDK：

```bash
cd XboxDownload.Web
CONFIG_DIR=./config dotnet run
```

网页默认 `http://127.0.0.1:8080`。Linux 下绑定 53/80 需要 root 或 `CAP_NET_BIND_SERVICE`。
