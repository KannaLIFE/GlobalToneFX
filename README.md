# GlobalToneFX

**简体中文** · [English](README.en.md)

把播放器里的**均衡器 / 环境音效（混响）/ 增强音效**搬到 **Windows 全局**——所有程序的声音都先经过这套处理再输出，并做成托盘常驻、开机自启的小工具。

> **本项目与任何音乐软件厂商无关，不是官方项目。**
> 内置的是一份**音效参数**（均衡器增益曲线、混响时长这类数值），不含任何厂商的程序文件、界面素材或音频资源。
> 混响由本项目自己合成的脉冲响应实现，与任何第三方的算法实现无关。

![界面语言](https://img.shields.io/badge/i18n-简体中文%20%7C%20English-2ea44f)

![面板](docs/panel-zh.png)

---

## 它解决什么问题

主流音乐播放器的音效只在**播放器内部**生效——听歌时有，看视频、打游戏、开语音时就没有了。

Windows 本身没有系统级均衡器。要在系统层处理所有音频，只能挂到音频栈里。本项目用 **Equalizer APO** 作为全局引擎：

```
所有程序的声音 ──► [Equalizer APO 全局引擎] ──► 声卡 / 耳机
                          ▲
                          │ 读取配置 + 卷积 IR
                  ┌───────┴────────┐
                  │  GlobalToneFX   │  托盘程序：改参数 → 重写配置
                  └────────────────┘
```

- **均衡器** → 10 个 `Q=1.41` 的 peaking 滤波器级联
- **环境音效** → 自研 FDN 离线渲染成卷积 IR，交给 `Convolution` 全局加载
- **增强音效** → 临场感高架 + 氛围（混响湿声）+ 低音/高音架

## 下载哪个版本

| 版本 | 大小 | 需要什么 |
|---|---|---|
| `GlobalToneFX-*-win-x64-self-contained.exe` | **约 108 MB** | **什么都不用装**，双击即用 |
| `GlobalToneFX-*-win-x64-framework.zip` | **约 112 KB** | 需要先装 [.NET 9 桌面运行时](https://dotnet.microsoft.com/download/dotnet/9.0/runtime) |

两个版本功能完全一样，只是运行时是否打包的区别。**想省事就下大的，想省流量就下小的再装运行时。**

> 到 [Releases](https://github.com/KannaLIFE/GlobalToneFX/releases) 页面挑最新一版下载。

## 安装

### 第 1 步：装 Equalizer APO（需管理员，一次性）

从 [官方发布页](https://sourceforge.net/projects/equalizerapo/) 下载安装，在安装末尾的 **Configurator** 里勾选你的**默认播放设备**，重启。

### 第 2 步：把本程序的配置接进去（需管理员，一次性）

**最省事的方式**：打开程序面板，顶部会显示「Equalizer APO 还没接入」，点右边的
**「一键接入（需管理员）」**，在 UAC 弹窗里点是——它会自己把该写的行写进去。

想手动来的话，在 `C:\Program Files\EqualizerAPO\config\config.txt` 末尾加一行：

```txt
Include: C:\Users\Public\Documents\GlobalToneFX\apo_live.txt
```

> 路径必须是**纯 ASCII**。Equalizer APO 解析中文路径会失败，所以配置和 IR 都放在
> `C:\Users\Public\Documents\GlobalToneFX\`（所有用户可写、免管理员）。

### 第 3 步：运行

双击 `GlobalToneFX.exe` 驻留托盘。**23 个均衡器预设和 10 个环境音效是内置的**，打开就能选。

| 操作 | 效果 |
|---|---|
| 左键单击托盘图标 | 展开调节面板 |
| 右键托盘图标 | 打开控制面板 / 开机自启 / 语言 / 退出 |
| 关掉面板窗口 | 收进托盘，不退出 |
| 面板里改任何一项 | 立刻自动生效（写入配置 + 重建混响 IR），没有「应用」按钮 |

## 预设

内置的那 23 + 10 个预设够用就直接用，不用管这一节。

想换成你自己客户端上的那一份时，点面板顶部的「从客户端更新…」：

```powershell
GlobalToneFX.exe --extract-presets
```

> ⚠️ **运行前必须先手动打开播放器的「音效」面板**（点到能看见均衡器滑杆那一页）。
> 音效面板是客户端的独立子页面，程序没法自己打开它，只能等你打开后再接上。

成功后写出 `C:\Users\Public\Documents\GlobalToneFX\presets_extracted.json`，**之后启动优先用它**；
想换回内置的，删掉这个文件即可。`--list-presets` 会显示当前用的是哪一份。

自动提取失败时用兜底模式——你自己点预设，程序只监听参数变化：

```powershell
GlobalToneFX.exe --watch-presets 300
```

> 内置的是**参数**——10 个增益值、混响时长这类数值，不含音频素材、界面素材或任何厂商的程序文件。
> 混响由本项目自己合成脉冲响应实现。

## 削波

均衡器把某些频段抬起来，抬多了就会过 0 dBFS 削波（听感上是破音）。所以每次应用时，程序
会把当前的整条滤波链（10 段峰值 + 低架 + 高架）在 10 Hz ~ 22 kHz 上扫一遍，算出**实际合
成峰值**，再写一条等量的负增益 `Preamp` 把它抵消掉——抬头多少就压多少，输出不会越界。

峰值旁边的注释会写在配置里，比如 `Preamp: -10.61 dB` 对应 `# 链路峰值 +10.61 dB`，对不上
就说明配置被改过。

## 混响音调（三段）

环境音效下面还有一节「混响音调（三段）」，对应客户端数据里的 `rvb.tc`：

| 段 | 形状 | 频率范围 | 增益 |
|---|---|---|---|
| 低架 | LS | 80 Hz ~ 400 Hz | ±12 dB |
| 中峰 | PK | 500 Hz ~ 4 kHz | ±12 dB |
| 高架 | HS | 4 kHz ~ 16 kHz | ±12 dB |

它只作用于**混响湿声**（干声原样通过），所以调它是在改混响的音色，不会动到原声。选环境预设
时会跟着预设重置；手动拖过之后以你拖的为准。增益为 0 的那段不参与运算。

> 内置的 10 个预设里，这三个增益**几乎全是负值**——客户端的混响整体偏暗：削低频防浑浊、
> 削 2 kHz 去鼻音、削高频模拟空气吸收。唯一例外是「声乐板」，2 kHz 给到 +4 dB。

## 语言

界面支持**简体中文 / English**，托盘右键 →「语言 / Language」即时切换，设置会记住。

初始语言：`--lang zh|en` > 上次的选择 > 跟随系统。**命令行输出目前固定中文。**

配置数字一律用 `.` 作小数点（内部强制 `InvariantCulture`），避免德语/法语等区域写出
`-12,09` 导致 Equalizer APO 解析失败。

## 从源码构建

```powershell
.\publish.ps1              # 自包含单文件，约 108 MB
.\publish.ps1 -Framework   # 框架依赖，约 112 KB
```

## 命令行

```powershell
GlobalToneFX.exe --selftest             # 自检：滤波器、IR、防削波、区域设置、原子写
GlobalToneFX.exe --write-config         # 生成配置 + IR
GlobalToneFX.exe --render-ir out.wav    # 只渲染混响 IR
GlobalToneFX.exe --measure-reverb       # 实测混响 T30（可加参数：--measure-reverb 4.5 2）
GlobalToneFX.exe --list-presets         # 查看预设载入状态与内容
GlobalToneFX.exe --apo-status           # Equalizer APO 装了没、接入了没、日志在哪
GlobalToneFX.exe --log [行数]            # 打印日志路径并吐出最后 N 行（默认 40）
GlobalToneFX.exe --uninstall [--purge]  # 关自启；--purge 连数据目录一起删
GlobalToneFX.exe --extract-presets      # 从本机客户端提取预设（--no-restore --no-launch --verbose）
GlobalToneFX.exe --watch-presets [秒]    # 半自动：监听参数文件变化并记录
GlobalToneFX.exe --dump-ncae [路径]      # 解码 .ncae 音效文件
GlobalToneFX.exe --enable-autostart     # 开自启
GlobalToneFX.exe --disable-autostart    # 关自启
GlobalToneFX.exe --link-apo             # 接入 Equalizer APO（需管理员）
GlobalToneFX.exe --unlink-apo           # 移除接入（需管理员）
GlobalToneFX.exe --lang zh|en           # 指定界面语言
```

## 自定义预设

调好参数后点面板底部的**「保存当前为预设…」**，起个名字，它会同时出现在均衡器和环境音效
两个下拉框里（存的是当前这整套参数，两边都能直接选回来）。

存在 `C:\Users\Public\Documents\GlobalToneFX\user_presets.json`，和「内置」「从客户端更新…」
两份并列显示、同名覆盖；删掉这个文件就等于丢掉自定义预设，其它不受影响。

## 出问题时

托盘右键 →**「打开日志」**（或 `--log`）看最后几十行。托盘程序没有控制台，所有异常
（写配置失败、IR 渲染异常、APO 没装）都只落在 `C:\Users\Public\Documents\GlobalToneFX\app.log`，
超过 256 KB 会滚一份 `app.old.log`。

## 卸载

托盘右键 →**「卸载 / 移除接入…」**，它会一次性做完：从 `config.txt` 移除 Include 行（提权）、
关闭开机自启、删掉数据目录里的配置 / IR / 自定义预设 / 日志。然后自己把 exe 删掉即可。

Equalizer APO 是独立安装的，不受影响——不需要的话到「设置 → 应用」里单独卸载。

命令行等价：`GlobalToneFX.exe --unlink-apo`（需管理员）+ `GlobalToneFX.exe --uninstall --purge`。

## 混响还原程度（实测）

用 `--measure-reverb` 做 Schroeder 反向积分测 T30：

| 频段 | 目标 | 实测 |
|---|---|---|
| 125 Hz | dtime | 0.98x |
| 500 Hz | dtime | 1.00x |
| 1 kHz | dtime | 1.00x |
| 2 kHz | dtime | 1.00x |
| 8 kHz | — | 0.84x（按 hfdamping 设计值提前衰减） |
| **中频均值** | **dtime** | **1.00x** |

`dtime=4.5` 时实测：`hfdamping=0` → 1.01x，`=2` → 1.00x，`=5` → 0.99x，`=8` → 0.98x。

实现要点：

- 每条延迟线的反馈增益按**实际取整后的长度**算：`g = 10^(-3·T/T60)`
- 反馈矩阵用归一化 Hadamard（酉矩阵，谱半径 1）
- `hfdamping` 先解释成「高频 T60 相对中频的倍数」，再反解反馈低通系数
- `diffusion` 用 Schroeder 全通扩散器（幅度恒为 1，不影响衰减时间）
- `rshape` 改变延迟线长度分布，`density` 控制早期反射抽头数

## 增强音效的映射

| 参数 | 实现 | 映射 |
|---|---|---|
| `presence` 临场感 | 3 kHz 高架 | 0~10 → 0~6 dB |
| `ambience` 氛围 | 混响湿声增益 | 0~4 → 0~2 dB |
| `stereoizer` 环绕强度 | **未实现** | 需要 M/S 矩阵，APO 配置语言表达不了 |
| `sshaper` 瞬态塑形 | **未实现** | 需要专用瞬态算法 |

> 这两项的映射系数是**工程取值，不是逆向所得**——参数名和取值区间来自客户端数据，
> 但「5 对应 +3 dB」这种换算没有依据，只是听感上合理的近似。

## 诚实边界

1. **混响是自研 FDN 近似**，不是原厂算法。参数完整、衰减时长对齐，听感接近但不逐样本等价。
2. **`rshape` / `density` / `q` 的语义是推断的**，不是从客户端逆向出来的；`q` 目前未参与计算。
3. **全局生效需要装 Equalizer APO（管理员）**——本程序只生成配置，不装驱动。
4. **WASAPI 独占 / ASIO / 部分游戏**会绕过系统 APO，不生效（Windows 机制）。
5. 机器上若同时装了其他音效驱动（Nahimic、Dolby、DTS 等），可能叠加或冲突，建议只留一个。
6. 预设自动提取依赖客户端界面，改版后可能失效，请用 `--watch-presets` 兜底。

## 参考与致谢

`.ncae` 格式解析（`--dump-ncae`）参考了下列资料里的**文件格式与算法事实**。
代码为本项目独立实现，未复制或移植其文字与代码，因此不构成对上述作品的改编：

- 洛璃《[逆向网易云音乐 NCAE 音效格式](https://cialo.site/posts/ncae-reverse/)》— CC BY-NC-SA 4.0
- [AllenHeartcore/audioeffect-ncm](https://github.com/AllenHeartcore/audioeffect-ncm) — GPL-3.0
  （上一篇文末列出的开源实现；本项目未直接使用其代码）

全局音效引擎 [Equalizer APO](https://sourceforge.net/projects/equalizerapo/)（GPL-2.0）：
本项目只生成它读取的配置文本，不包含、不修改、不分发它本身。

> 以上致谢**不改变**本项目代码的 MIT 许可。

## 许可

代码 MIT。

内置的预设是**音效参数**（10 个增益值、混响时长这类数值），不含音频素材、界面素材，也不含任何厂商的程序文件。
混响由本项目自己合成脉冲响应实现，没有使用任何第三方的算法实现或代码。
