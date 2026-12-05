# GlobalToneFX

把播放器里的**均衡器 / 环境音效（混响）/ 增强音效**搬到 **Windows 全局**——所有程序的声音都先经过这套处理再输出，并做成托盘常驻、开机自启的小工具。

> **本项目与任何音乐软件厂商无关，不是官方项目。**
> 仓库内**不含**任何厂商的预设数据或程序文件；预设由使用者在自己机器上生成，仅本地使用。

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

## 安装

### 第 1 步：装 Equalizer APO（需管理员，一次性）

从 [官方发布页](https://sourceforge.net/projects/equalizerapo/) 下载安装，在安装末尾的 **Configurator** 里勾选你的**默认播放设备**，重启。

### 第 2 步：把本程序的配置接进去（需管理员，一次性）

在 `C:\Program Files\EqualizerAPO\config\config.txt` 末尾加一行：

```txt
Include: C:\Users\Public\Documents\GlobalToneFX\apo_live.txt
```

> 路径必须是**纯 ASCII**。Equalizer APO 解析中文路径会失败，所以配置和 IR 都放在
> `C:\Users\Public\Documents\GlobalToneFX\`（所有用户可写、免管理员）。

### 第 3 步：生成你自己的预设

见下一节。**不做这一步，程序能跑但没有预设可选。**

### 运行

双击 `GlobalToneFX.exe` 驻留托盘。

| 操作 | 效果 |
|---|---|
| 左键单击托盘图标 | 展开调节面板 |
| 右键托盘图标 | 打开控制面板 / 开机自启 / 退出 |
| 关掉面板窗口 | 收进托盘，不退出 |
| 面板里点「应用到全局」 | 写入配置 + 重建混响 IR |

## 提取预设

本仓库不带预设。设备上跑一次：

```powershell
GlobalToneFX.exe --extract-presets
```

> ⚠️ **运行前必须先手动打开播放器的「音效」面板**（点到能看见均衡器滑杆那一页）。
> 音效面板是客户端的一个独立子页面，程序没法自己打开它，只能等你打开后再接上。
> 没打开的话会停在「等待面板」最多 120 秒。

成功后会写出 `C:\Users\Public\Documents\GlobalToneFX\presets_extracted.json`，
用 `--list-presets` 可以检查载入结果。

**自动提取失败时**用兜底模式——你自己点预设，程序只监听参数文件的变化：

```powershell
GlobalToneFX.exe --watch-presets 300
```

## 从源码构建

```powershell
.\publish.ps1              # 自包含单文件，约 110 MB，用户免装运行时
.\publish.ps1 -Framework   # 框架依赖，约 160 KB，用户需装 .NET 9 桌面运行时
```

框架依赖版必须在目标机器上安装
[.NET 9 桌面运行时](https://dotnet.microsoft.com/download/dotnet/9.0/runtime)，否则双击会报缺少运行时。

## 命令行

```powershell
GlobalToneFX.exe --selftest             # DSP 自检（均衡器增益 + IR 渲染）
GlobalToneFX.exe --write-config         # 生成配置 + IR
GlobalToneFX.exe --render-ir out.wav    # 只渲染混响 IR
GlobalToneFX.exe --measure-reverb       # 实测混响 T30（可加参数：--measure-reverb 4.5 2）
GlobalToneFX.exe --extract-presets      # 提取预设（--no-restore --no-launch --verbose）
GlobalToneFX.exe --watch-presets [秒]    # 半自动：监听参数文件变化并记录
GlobalToneFX.exe --list-presets         # 查看本地预设载入情况
GlobalToneFX.exe --dump-ncae [路径]      # 解码 .ncae 音效文件
GlobalToneFX.exe --enable-autostart     # 开自启
GlobalToneFX.exe --disable-autostart    # 关自启
```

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

`s=4.5` 时实测：`hfdamping=0` → 1.01x，`=2` → 1.00x，`=5` → 0.99x，`=8` → 0.98x。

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
6. **均衡器的全自动提取在部分客户端版本上不可靠**（合成事件会「慢一拍」），
   环境音效实测 10/10 正常。均衡器建议用 `--watch-presets`。

## 许可

代码 MIT。预设参数是使用者在自己机器上生成的运行时数据，不在本仓库内，也不在本许可范围内。
