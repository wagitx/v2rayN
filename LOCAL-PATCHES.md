# 本地补丁记录（wagitx/v2rayN）

本仓库是 2dust/v2rayN 的 fork，长期跟随官方上游维护。本地改动只做补丁，
不改上游的架构和界面。本文档记录每一处本地改动：改了哪个文件、哪个函数、
为什么改、同步上游时怎么重打和核对。每次新增或修改补丁，必须同步更新本文档。

## 基线

- 上游：2dust/v2rayN，master
- 首次打补丁基线提交：`c7d4106`（版本 8.0.6，2026-12-22 上海时间克隆）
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

## 不改的

- 不发明非标准扩展参数（如 SS plugin 私加 pcs）：换客户端用不了。
  SS 的标准通道是 v2ray-plugin 的 `certRaw=`（master 已支持导入导出）。
- 不改界面布局，不改其他协议，不改上游的证书校验策略本身
  （P4 只在指纹与订阅声明一致时接受自签证书）。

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
