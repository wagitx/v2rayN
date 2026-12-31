# 本地补丁记录（wagitx/v2rayN）

本仓库是 2dust/v2rayN 的 fork，长期跟随官方上游维护。本地改动只做补丁，
不改上游的架构和界面。本文档记录每一处本地改动：改了哪个文件、哪个函数、
为什么改、同步上游时怎么重打和核对。每次新增或修改补丁，必须同步更新本文档。

## 基线

- 上游：2dust/v2rayN，master
- 首次打补丁基线提交：`c7d4106`（版本 8.0.6，2026-12-22 上海时间克隆）
- 当前上游基线：`fe2afb8`（8.0.7 之后，2026-12-31 上海时间合并；
  冲突 5 文件：CoreConfigHandler、ShadowsocksFmt、SingboxDns、
  SingboxRouting、V2rayDns，均已按补丁语义解并复核）
- 目标：自签 TLS 节点订阅导入后零手动，Xray 与 sing-box 双内核都通，
  导出再导入不丢参数。只用标准协议参数，不发明非标准扩展参数。

## 同步上游流程

1. 拉上游 master，merge 或 rebase 到本仓库 master。
2. 冲突优先看本文档「改动清单」列出的文件；上游若已实现同等功能，
   删掉对应本地补丁并在本文档标注「上游已合并，补丁移除」及上游提交号。
3. 同步后按「验收」一节逐项复测，全部通过再推送。
4. 本文档本身是本地新增文件，与上游无冲突，同步时保留。

## 改动清单

状态图例：计划中 / 已改待测 / 已验证 / 上游已合并已移除。

### P1 vless 导入/导出保留 allowInsecure

- 状态：已改已测（见变更日志）
- 文件：`v2rayN/ServiceLib/Handler/Fmt/BaseFmt.cs`（导入解析）、
  `v2rayN/ServiceLib/Handler/Fmt/VLESSFmt.cs`（导出，待核查确切位置）
- 现状：master 的 `BaseFmt.ResolveUriQuery` 已解析 `pcs` 到 `CertSha`，
  `ToUriQuery` 已导出 `pcs`；但不解析 `allowInsecure/insecure`，
  vless 导入丢跳过验证标志，导出也不写回。trojan 有自己的解析
  （`TrojanFmt.cs` 的 `_insecureQueryKeys`），不受影响。
- 改法：导入时解析 `allowInsecure=1/true`、`insecure=1/true` 写入
  `ProfileItem.AllowInsecure`；导出时为真则写回，与 trojan 现有写法一致。
- 原因：sing-box 转换用 `AllowInsecure` 生成 `tls.insecure`
  （`SingboxOutboundService.cs`），导入丢了它 sing-box 下自签节点不通。

### P2 SS plugin 导入/导出保留 sni 与 skip-cert-verify

- 状态：已改已测（见变更日志）
- 文件：`v2rayN/ServiceLib/Handler/Fmt/ShadowsocksFmt.cs`
- 现状：`ResolveSip002` 解析 v2ray-plugin 时只取 mode/host/path/tls/
  certRaw/mux，`Sni` 直接用 host 值，忽略 `sni=` 和 `skip-cert-verify=`；
  `ToUri` 导出 plugin 时不写 sni 与 skip-cert-verify
  （有完整证书 PEM 时写标准参数 `certRaw=`，这点 master 已支持，保留）。
- 改法：导入解析 `sni=` 覆盖 Sni、`skip-cert-verify=true/1` 写入
  `AllowInsecure`；导出时 tls 场景写回 `sni=`（Sni 非空时）和
  `skip-cert-verify=true`（AllowInsecure 为真时）。

### P3 sing-box 转换保留证书相关字段

- 状态：已改已测（见变更日志）
- 文件：`v2rayN/ServiceLib/Services/CoreConfig/Singbox/SingboxOutboundService.cs`
  的 `FillOutbound` 中 Shadowsocks 分支
- 现状：非 SS 节点 tls 已写 `insecure=GetAllowInsecure()`、有 PEM 时写
  `tls.certificate` 并关 insecure，无需改；SS 的 plugin_opts 只写
  mode/host/path/tls/certRaw/mux，不写 sni 与 skip-cert-verify。
- 改法：SS plugin_opts 在 tls 后补 `sni=`（Sni 非空时）和
  `skip-cert-verify=true`（AllowInsecure 为真时），与 P2 导出写法一致。
  2026-12-22 实测补充：sing-box 的 v2ray-plugin 实际忽略 sni 与
  skip-cert-verify，拿 host 当 TLS server name 验证书（源码
  transport/sip003/v2ray.go），只认 certRaw 固定证书。自签固定证书
  场景下 Sni 与 host 不同时，plugin_opts 的 host 改写为 Sni，
  否则证书域名对不上；正常 CA 节点 host 与 Sni 相同，不受影响。

### P4 自动获取完整证书（零手动）

- 状态：已改已测（见变更日志）
- 文件：`v2rayN/ServiceLib/Manager/CertPemManager.cs` 新增
  `EnsureNodeCertAsync(ProfileItem)`；调用处
  `v2rayN/ServiceLib/Handler/CoreConfigHandler.cs` 的
  `GenerateClientConfig` 与两个 `GenerateClientSpeedtestConfig` 重载
  （生成配置前，即点测试/连接时自动执行，不拖慢订阅导入）
- 现状：`GetCertPemAsync/GetCertChainPemAsync` 已能连节点地址取证书，
  但校验走正规 CA 链，自签证书判失败；只有编辑界面的手动按钮调用
  （`AddServerViewModel.FetchCertCmd`）。
- 改法：节点为 tls、自签场景（带 pcs 或 AllowInsecure）且完整证书 PEM
  为空时，导入后或首次连接/测试前自动连节点地址:端口取证书；
  带 pcs 时算 SHA256 指纹与 pcs 比对，对上才把 PEM 填入 `ProfileItem.Cert`
  并落库，对不上不填；无 pcs（如 SS）首次信任填入。
  全程不需要用户操作，取不到不阻塞导入，连接时再重试。

### P5 订阅更新保留手动/自动证书字段

- 状态：已改已测（见变更日志）
- 文件：`v2rayN/ServiceLib/Handler/Data/ConfigDbHandler.cs` 的
  `AddBatchServers`，在删除旧订阅节点（`RemoveServers`）之前
- 改法：用上游现成的 `FindMatchedProfileItem` 匹配新旧节点，
  新节点 Cert/CertSha 为空而旧节点有时拷贝过来并 `UpdateAllAsync` 落库，
  避免自动获取的 PEM 被订阅刷新冲掉。

### P6 强制直连/代理列表（对齐 Clash 脚本覆写）

- 状态：已改已测（生成配置测试，见变更日志）
- 文件：`Models/Configs/ConfigItems.cs`（RoutingBasicItem 加
  ForceProxyDomains/ForceDirectDomains 运行时字段）、
  `Handler/Data/ClashAlignStore.cs`（权威存储 guiConfigs/clashAlign.json，
  随备份 zip 走、官方原版不碰、来回切换不丢；不进仓库）、
  `Common/RoutingRuleUtils.cs`（ParseForcedList/BuildForcedRules/
  GetEffectiveRules）、双内核路由与 DNS 生成共 5 处读规则改走
  GetEffectiveRules（V2rayRoutingService、V2rayDnsService、
  SingboxRoutingService、SingboxDnsService 两处）、
  `ViewModels/ForceRoutingViewModel.cs` + Desktop `ForceRoutingWindow`
  （路由设置顶部菜单「强制直连/代理」按钮，两块文本框一行一条）
- 规则：裸域名后缀匹配（domain:），keyword:/full:/domain:/regexp:/
  geosite: 原样，IP/CIDR/geoip: 走 IP 条件；域名与 IP 分开成两条规则
  （同条是 AND）。生成时前置最前，代理列表在直连列表前，RuleType=ALL
  使 DNS 分流自动派生，双内核一致。列表默认空，用户粘贴一次。
- 不改：Clash(mihomo) 内核生成不套强制列表；测速配置不套。

### P7 内置预设「V4-对齐ACL4SSR」+ 一次性迁移（认旧备份）

- 状态：已改已测（纯配置迁移与预设内容有测试；DB/备份路径未实机测）
- 文件：`Sample/custom_routing_clashalign`（新预设：广告拦截、
  微软/苹果强制直连、私网直连、国内公共 DNS 直连、google/AI/油管/
  奈飞/电报等国外代理、geosite:cn + geoip:cn 直连，不含阻断
  udp443；兜底代理 FinalOutboundTag=proxy，DomainStrategy=IPIfNonMatch）、
  `ServiceLib.csproj`（嵌入资源）、`Handler/Data/ConfigDbHandler.cs`
  （InitBuiltinRouting 加第四套、EnsureClashAlignPreset、
  ApplyClashAlignConfig 纯函数、MigrateClashAlign）、
  `Manager/AppManager.cs`（InitComponents 调用迁移）
- 迁移：标记双存（guiNConfig.json 的 RoutingBasicItem.ClashAlignVersion
  + clashAlign.json 的 Version），任一缺失即迁移一次。旧备份恢复
  （本地 zip 与 WebDAV 两途径，恢复后都重启进此检查）会带回无标记的
  guiNConfig.json，从而触发迁移；列表从 clashAlign.json 保留不丢。
  启动发现缺标记即迁移一次：
  先把两文件备份到 guiBackups/*.bak-clashalign-时间戳，再改约定字段
  （IPIfNonMatch、全国内直连开、DNS 223.5.5.5/119.29.29.29、fake-ip
  开+全局、拦截 AAAA、hosts 开、嗅探 http/tls/quic、RouteOnly 关
  含 TUN XrayRouteOnly、局域网关、TUN IPv6 关、XudpProxyUDP443=allow），
  确保预设存在并切为当前规则集。节点、订阅、用户自有规则集保留；
  标记置 1 后永不重迁，用户之后改的设置不被覆盖。

### P8 DNS 全国内直连开关 + fake-ip 黑名单 + AAAA 拦截顺序

- 状态：已改已测（双内核生成配置测试）
- 文件：`Models/Configs/ConfigItems.cs`（SimpleDNSItem.AllDirectDns）、
  `ViewModels/DNSSettingViewModel.cs` + Desktop DNS 设置基本页加
  「全国内直连」开关行、V2rayDnsService、SingboxDnsService、
  `Sample/singbox_fakeip_filter`（补 arpa/private 后缀）
- 改法：开关开时 Xray 远程 DNS 列表换国内直连列表、DNS 出站改直连
  （不再跟兜底走代理）；sing-box 远程服务器换国内地址且去掉
  detour=proxy、dns.final=直连。Xray 全局 fake-ip 改黑名单制：
  fakedns 匹配 keyword:.（全域名），排除项 geosite:private、
  domain:lan/local/arpa/localhost、keyword:ntp 由排在 fakedns 前的
  国内直连服务器真实解析。sing-box 拦截 AAAA 规则移到 fake-ip
  规则之前，AAAA 不再拿到 fake 答案（Xray 已有 queryStrategy=UseIPv4）。

### P9 一键导入改贴 ACL4SSR 完整配置

- 状态：已改已测（转换逻辑测试；下载与窗口未实机测）
- 文件：`Services/Acl4SsrImportService.cs`（新增）、
  `ViewModels/AclImportViewModel.cs` + Desktop `AclImportWindow`、
  `ViewModels/RoutingSettingViewModel.cs`（一键导入按钮改开导入窗口，
  不再重新生成内置三套）、`ViewModels/RoutingRuleSettingViewModel.cs`
  （规则集 Url 是 ACL 链接时重新拉取走 ACL 转换刷新）
- 规则：只认带 rule-providers + rules 的完整 YAML（链接或本地文件），
  不符合直接提示，不支持单个 .list。逐个下载 provider 展开转换
  （DOMAIN-SUFFIX->domain:、DOMAIN->full:、DOMAIN-KEYWORD->keyword:、
  IP-CIDR/6->Ip、GEOIP->geoip:、GEOSITE->geosite:、PROCESS-NAME->Process、
  DST-PORT->Port、MATCH->兜底出站；domain/ipcidr/classical 三种
  behavior 都支持，大列表 5000 一条分片）。分组按文件自己默认走：
  节点选择/漏网之鱼->代理、全球直连->直连、全球拦截/应用净化->拦截，
  其余分组按其首项递归。新建规则集并自动切换，旧的保留，链接存
  Url 字段。SRC-IP-CIDR 等无对应项的规则跳过并计数提示。
  导入不套 P7 默认预设，完全按文件走。
- 不做：Dialer 前置代理组（v2rayN 本身有前置代理）。

### P10 界面文案硬编码中文

- 状态：已改
- 新窗口与新开关的文案直接写中文，不进 ResUI 资源（免四语资源文件
  冲突）；同步上游时这几处界面文件按本文档清单核对。
  WPF（v2rayN.Windows）未加新窗口，desktop 版为准。

### P11 TCP 自签节点不被自动抓的证书 PEM 顶掉 pcs/insecure

- 状态：已改待实机验证
- 文件：`V2rayOutboundService.cs`（Xray tlsSettings 生成）、
  `SingboxOutboundService.cs` 的 `FillOutboundTls`
- 现状：P4 自动抓证书对 TCP 节点能抓到 PEM，生成配置时 PEM 优先于
  pcs（Xray 写 certificates+disableSystemRoot，sing-box 写
  tls.certificate 并关 insecure）。agsbx 自签证书只有 CN、无 SAN，
  完整验证主机名对不上，vless xhttp-tls（35184）与 anytls-tls
  （35191）实测 -1；UDP 节点抓不到证书、保留 pcs/insecure 反而通。
- 改法：Xray 侧节点带 pcs 时只写 pinnedPeerCertSha256，不写 PEM；
  sing-box 侧节点带 insecure 或 pcs（且已抓到 PEM，抓取时已按 pcs
  核对指纹）时保持 insecure=true，不写 tls.certificate。无 pcs、
  无 insecure 的节点维持原 PEM 完整验证。
- 原因：pcs/insecure 是订阅声明的验证方式，自动抓的 PEM 不应改变
  验证语义；CN-only 自签证书过不了 SAN 主机名验证。

### P12 节点右键「快捷编辑」批量改备注/主机/全局替换

- 状态：已改待实机验证
- 文件：`Handler/QuickEditHandler.cs`（核心逻辑）、
  `ViewModels/QuickEditViewModel.cs` + Desktop `QuickEditWindow`
  （弹窗，覆盖一个文本框、替换上下两个）、`ProfilesViewModel.cs`
  （五条命令）、Desktop `ProfilesView.axaml(.cs)`（右键菜单
  「编辑」下加「快捷编辑」三级子菜单）、`SimpleViewLocator.cs`
- 规则：作用于全部选中节点。备注、主机各有覆盖/替换；全局只有
  替换（无全局覆盖），在备注、主机、SNI、证书验证名、传输
  Host/Path、gRPC Authority/ServiceName 中查找替换，典型场景是
  源域名换 CF Worker 域名一处填、处处换。UUID、密码、用户名、
  公钥、ShortId、证书、ECH 等凭据密钥字段永不触碰。覆盖内容
  不能为空；替换原文本不能为空、新文本可为空（删除匹配部分）。
  纯文本匹配、区分大小写、全部出现处都换。改完落库、刷新
  列表，含当前活动节点时重载配置。

### P13 分组编辑恢复「序号」输入框

- 状态：已改待实机验证
- 文件：Desktop `SubEditWindow.axaml(.cs)`（备注/类型下加「序号」
  数字框，绑定 `SelectedSource.Sort`）；订阅设置列表
  `SubSettingWindow.axaml` 序号列由隐藏（IsVisible=False、表头
  「排序」、在最右）改为显示并挪到可选地址列前，表头「序号」
- 现状：8.x 拿掉了 7.x 分组设置里的序号框，但 `SubItem.Sort`
  字段、按 Sort 排序的查询、保存写回、新建自动 max+1 全在；
  订阅设置窗口另有上移/下移按钮（点完按 10、20、30 重编号）。
- 规则：编辑时显示当前序号，改完保存左侧列表立刻重排；新建填
  0 或不填排最后，填数字按数字排；相同数字谁前谁后不保证，
  建议留间隔（10、20、30）；负数排最前（「全部」伪分组恒第一）。

### P14 sing-box fragment 改回布尔格式

- 状态：已改待实机验证
- 文件：`SingboxConfig.cs`（fragment/tls_fragment 改回 bool，
  恢复 record_fragment/tls_record_fragment，删 Fragment4Sbox）、
  `SingboxOutboundService.cs`、`SingboxRoutingService.cs`
- 原因：上游 8.0.7 把 fragment 生成对象 {segment,record}，
  sing-box ≤1.14 要 bool、1.15 要字符串，两边都拒绝，开分片
  核心全起不来（2026-12-31 主人实机）。bool 在 1.15 只是
  弃用仍接受，改回 bool 两边都通。

### P15 Xray 测速配置应用连接代理解析策略

- 状态：已改待实机验证
- 文件：`CoreConfigV2rayService.cs`（测速配置生成末尾）
- 原因：测速配置不走 GenDns，Strategy4ProxyDial（连接代理
  解析策略，如 UseIPv4）只在正常配置生效，测速仍按 IPv6
  拨节点域名（2026-12-31 主人实机：设 UseIPv4 后测速仍走
  IPv6 被重置）。补丁在测速配置里给代理出站填 sockopt
  domainStrategy，与正常配置一致。

## 不改的

- 不发明非标准扩展参数（如 SS plugin 私加 pcs）：换客户端用不了。
  SS 的标准通道是 v2ray-plugin 的 `certRaw=`（master 已支持导入导出）。
- 不改其他协议，不改上游的证书校验策略本身
  （P4 只在指纹与订阅声明一致时接受自签证书）。
- 界面布局只动 P6/P8/P9 列出的入口（路由设置顶部按钮、DNS 开关行、
  两个新窗口），其余不动。

## 验收

以自签 TLS 的 ws 三节点订阅（vless/trojan/SS，IP 直连、自签证书、
SNI 与地址不同）为样本：

1. 导入后不打开编辑、不填任何字段，Xray 内核测试三条全通。
2. 切 sing-box 内核，同样零手动，三条全通。
3. 导出三条链接再导入，pcs、allowInsecure、sni、skip-cert-verify、
   certRaw 等参数不丢，仍全通。
4. 订阅更新后证书字段不丢，仍全通。
5. 正常 CA 证书节点导入、连接、导出行为与上游一致，无回归。

## 变更日志

- 2026-12-22（上海时间）：建档。基线 c7d4106。核查确认 master 已有
  pcs 导入导出、SS certRaw 导入导出、sing-box tls.certificate/insecure
  转换；缺口为 P1、P2，P3/P4/P5 待细化核查。
- 2026-12-22（上海时间）：P1–P5 全部本地改完（未推送）。
  新增单元测试 `v2rayN/ServiceLib.Tests/Fmt/LocalPatchFmtTests.cs`
  覆盖 P1/P2 导入导出往返。工作流禁用走 GitHub 网页仓库设置，
  不改 `.github/workflows/` 文件，免同步上游冲突。
- 2026-12-22（上海时间）：本地验证结果。ServiceLib 编译通过；
  新增往返测试与原有 SS 测试共 9 个全过；全量 ServiceLib.Tests
  586 个中 16 个下载/网络类失败，干净上游代码同环境同样失败，
  与本地补丁无关。P4 自动取证书的运行时连通未在本机测成
  （本机环境拦截 dotnet 程序的 TCP 连接），逻辑已核查，
  并修复回调重复设置会抛异常的问题；最终以 Windows 云编译包
  导入真实订阅点测试验收。工作流已在 GitHub 仓库设置中禁用
  14 个、update-cert 为 fork 默认禁用，只保留 build-windows、
  build、package-zip、test 四个 active。
- 2026-12-22（上海时间）：用户实测 Xray 内核三条全通，sing-box 下
  SS 不通，配置里 sni/skip-cert-verify/certRaw 均已带上（P2/P3/P4 生效），
  根源是 sing-box v2ray-plugin 忽略 sni/skip-cert-verify、用 host
  验证书。P3 补充 host 改写为 Sni 的修正后重新推送验证。
- 2026-12-22（上海时间）：发布方式定为官方流程，不另写工作流。
  推送只编译本体 artifact（不带核心）；发完整包时手动触发
  build-windows-desktop 并填 release_tag，打包步骤从
  2dust/v2rayN-core-bin 合并 bin，upload-sign 用仓库 secret
  GPG_PRIVATE_KEY 签名后上传 Releases。fork 签名密钥为本地生成，
  指纹 584F86A24B9EE7DB86696EB2C3D0D641E751DDBA，私钥只存
  GitHub secret。build-windows-desktop 已重新启用（用户用
  desktop 版完整包）；首个完整包 release 8.0.6-local.1，
  v2rayN-windows-64-desktop.zip 141.3MB。
- 2026-12-22（上海时间）：release 命名规则（用户定）：上游版本号
  + `-fix`，同上游版本后续发布往后排 `8.0.6-fix.1`、`8.0.6-fix.2`；
  上游升版后换新版本号重新从 `-fix` 排。首个 release 已由
  8.0.6-local.1 改名为 8.0.6-fix，旧 tag 已删除。同名 tag
  重新触发发布会覆盖同名资产（upload overwrite），但默认
  不覆盖、递增 fix 序号，免分不清哪一版。
- 2026-12-22（上海时间04:09）：用户用 8.0.6-fix 完整包实测验收
  通过：订阅导入零手动，Xray 与 sing-box 双内核 vless/trojan/SS
  三条全通。导出链接核对无参数丢失：vless/trojan 带
  allowInsecure/insecure、sni、pcs、fp、alpn、host、path；
  SS plugin 带 tls、sni、skip-cert-verify、certRaw（自动取的
  固定证书）、mux。P1–P4 实机验证完成；P5 订阅更新保留证书
  尚未单独实机验证。

- 2026-12-23（上海时间）：P6–P10 本地改完（对齐 Clash 一期）。
  新增测试 `ServiceLib.Tests/CoreConfig/ClashAlignTests.cs` 7 个全过
  （强制列表解析/顺序、预设内容、迁移幂等、双内核生成配置的强制
  前置/全国内直连/fake-ip/AAAA、ACL 转换与格式拒绝）；CoreConfig
  相关 136 个、Routing 相关 30 个、P1/P2 测试 2 个全过；
  ServiceLib 与 v2rayN.Desktop 本机编译通过（Desktop 需先
  git submodule update --init 拉 GlobalHotKeys）。未测：窗口实机
  操作、ACL 真实链接下载、迁移的 DB/备份落盘路径、TUN 实机、
  arm64。发布走 8.0.6-fix.1；同日按定版把列表/标记改存独立文件
  clashAlign.json 后以 8.0.6-fix.2 重新发布，fix.1 作废勿用。
- 2026-12-23（上海时间）：用户实机验收 fix.2 通过（v.cd 强制直连/代理
  切换在连接日志中均正确显示），发布 8.0.6-fix.3（预设默认名改
  「V4-对齐ACL4SSR」、两窗口说明改专业文案）。同日发现 github.com
  命中 geosite:microsoft 直连（微软含 github 域名）：预设保持直连在前、
  微软直连之前加 geosite:github 例外代理，ACL 导入同样把 Github
  分组规则提前到微软分组之前；已迁移安装启动时按标记版本 2 刷新
  预设规则（删掉的预设不重建，其余设置不动，刷新前备份）。
  发布 8.0.6-fix.4。
- 2026-12-23（上海时间）：强制代理/直连在 sing-box 生成时改为命名
  内联规则集（inline rule_set，tag 为强制代理/强制直连），连接页
  路由链只显示名字不再显示整串域名；匹配逻辑与 DNS 分流不变，
  Xray 生成不变。发布 8.0.6-fix.5。
- 2026-12-23（上海时间）：标题加 fork fix 版本号（Utils.LocalFixVersion
  常量，只拼完整版标题字符串，短版本号/更新检查不动；发布检查清单：
  每次发 fix 版先把该常量改成新序号）；规则集设置里规则启用勾选框
  去掉只读、可直接点击切换（上游为只读显示，禁用须进详情窗口）。
  发布 8.0.6-fix.6。
- 2026-12-23（上海时间）：工作流精简。build-windows-desktop.yml
  去掉 push 触发与 AOT 构建/打包任务，只手动发版；build.yml 加
  archs 参数（默认双架构），desktop 发版只传 x64；WPF 版
  build-windows.yml 在仓库设置禁用。发版只出
  v2rayN-windows-64-desktop.zip 一个包，推代码只跑 Code Test。
- 2026-12-23（上海时间）：P11。用户实机测 agsbx 节点，esv/haxa 的
  anytls-tls 35191 与 vless xhttp-tls 35184 为 -1，其余通；导入导出
  参数无丢失，定位为 P4 抓到的 CN-only 自签证书 PEM 顶掉
  pcs/insecure 后 SAN 主机名验证失败。按 P11 改双内核生成，
  LocalFixVersion 递增 fix.7，发布 8.0.6-fix.7 待实机验收。
- 2026-12-23（上海时间）：fix.7 首次发版打包失败，精简时漏了
  package-zip.yml 的 arch 矩阵（仍打包 arm64，但构建只产 x64，
  Restore build artifacts 失败）。补 archs 输入（默认双架构，
  desktop 发版只传 x64），与 build.yml 同写法后重新发版。
- 2026-12-23（上海时间）：规则启用勾选框修正（fix.6 只去只读不够：
  Avalonia DataGridCheckBoxColumn 要进编辑模式才切换，且列表是
  RulesItemModel 副本、保存时从未把 Enabled 写回 _rules，勾了也
  不落盘）。改模板列 CheckBox 单击直接切换（TwoWay 绑定），
  SaveRoutingAsync 保存前按 Id 把 Enabled 同步回 _rules。
  LocalFixVersion 递增 fix.8，发布 8.0.6-fix.8 待实机验收。
- 2026-12-24（上海时间）：新增 P12 快捷编辑（备注/主机覆盖与
  替换、全局仅替换且不碰凭据，空值规则见 P12）。新增单元测试
  7 个全过，Desktop 编译通过。LocalFixVersion 递增 fix.9，
  发布 8.0.6-fix.9 待实机验收。
- 2026-12-24（上海时间）：P12 实机验收通过。快捷编辑弹窗说明
  文案精简（全局/覆盖/替换三处提示各压到一句），仅本地提交、
  未推送未发版，待下次需求一并发布，届时再递增 LocalFixVersion。
- 2026-12-31（上海时间）：同步上游至 `fe2afb8`（8.0.7 后 8 个
  提交，落后 52 提交一次合完）。冲突 5 文件按补丁语义解：P4
  抓证书保留、上游 GetLocalPort 采用；SS 插件解析上游重构后
  P2 的 sni/skip-cert-verify 重新落位；sing-box 路由数据源接回
  GetEffectiveRules（上游改为直读 RuleSet 会绕过强制列表）；
  DNS 全直连开关适配上游新 ParseDnsAddresses 签名；Mux 上游改
  每节点设置，迁移默认值改写 Mux4RayUIItem。新增 P13 分组序号
  框，P12 文案精简一并发布。LocalFixVersion 随上游版本重置
  fix.1，发布 8.0.7-fix.1。Desktop 编译过；全量测试 690 个
  666 过、24 失败（全为本机网络/下载类，与补丁无关）。
- 2026-12-31（上海时间）：P13 补充，订阅分组设置列表序号列
  显示并挪到可选地址前、列宽收紧整表放进窗口，发布
  8.0.7-fix.2。
- 2026-12-31（上海时间）：交付改方案 B（主人选定）。多文件版
  整包挂在 8.0.7-fix.2 发布页（multifile zip，60.2 MB，无核心、
  无配置，覆盖时保留 guiConfigs 与 bin）。以后每次改动本机
  `./make-patch.sh <版本名>` 编译并按 patch-baseline.json 哈希
  只打包变化文件（通常 v2rayN.dll + ServiceLib.dll），补丁 zip
  直接发主人覆盖重启，不等 CI、不下完整包；正式发版仍走 CI
  完整包。基线随补丁更新并提交。
- 2026-12-31（上海时间）：P14 修复 fragment 格式，dll 补丁
  8.0.7-fix.3 直接交付。教训：同步上游必须核对核心版本兼容、
  实测生成配置能被核心接受，不默认保留旧 bin。
- 2026-12-31（上海时间）：P15 测速配置拨号策略，dll 补丁
  8.0.7-fix.4 直接交付。

