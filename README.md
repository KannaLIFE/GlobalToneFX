# GlobalToneFX

把播放器里的**均衡器 / 环境音效（混响）/ 增强音效**搬到 **Windows 全局**——所有程序的声音都先经过这套处理再输出，并做成托盘常驻、开机自启的小工具。

> **本项目与任何音乐软件厂商无关，不是官方项目。**
> 仓库内**不含**任何厂商的预设数据或程序文件；预设由使用者在自己机器上生成，仅本地使用。

---

## 它解决什么问题

主流音乐播放器的音效（均衡器、混响、环绕）只在**播放器内部**生效——你听歌时有，看视频、打游戏、开语音时就没有了。

Windows 本身没有系统级均衡器。要在系统层处理所有音频，只能挂到音频栈里。本项目用 **Equalizer APO** 作为全局引擎：

```
所有程序的声音 ──► [Equalizer APO 全局引擎] ──► 声卡 / 耳机
                          ▲
                          │ 读取配置 + 卷积 IR
                  ┌───────┴────────┐
                  │   GlobalToneFX  │  托盘程序：改参数 → 重写配置
                  └────────────────┘
```

- **均衡器** → 10 个 `Q=1.41` 的 peaking 滤波器级联，与常见播放器引擎同构
- **环境音效** → 自研 FDN（反馈延迟网络）离线渲染成卷积 IR，交给 `Convolution` 全局加载
- **增强音效** → 低音/高音架 + 立体声扩展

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

本仓库不带预设。先运行一次提取：

```powershell
GlobalToneFX.exe --extract-presets
```

程序会带调试端口重启目标播放器，逐个点开预设把参数读出来，写到
`C:\Users\Public\Documents\GlobalToneFX\presets_extracted.json`。

> 自动提取依赖客户端界面结构，改版后可能失效。失效时用兜底模式：
> `GlobalToneFX.exe --watch-presets 300`
> 你自己在播放器里点预设，程序只监听参数文件的变化并记录，不驱动界面。

### 第 4 步：运行

双击 `GlobalToneFX.exe` 驻留托盘。

| 操作 | 效果 |
|---|---|
| 左键单击托盘图标 | 展开调节面板 |
| 右键托盘图标 | 打开控制面板 / 开机自启 / 退出 |
| 关掉面板窗口 | 收进托盘，不退出 |
| 面板里点「应用到全局」 | 写入配置 + 重建混响 IR |

## 命令行

```powershell
GlobalToneFX.exe --selftest             # DSP 自检（均衡器增益 + IR 渲染）
GlobalToneFX.exe --write-config         # 生成配置 + IR
GlobalToneFX.exe --render-ir out.wav    # 只渲染混响 IR
GlobalToneFX.exe --measure-reverb       # 实测混响 T30（可加参数：--measure-reverb 4.5 2）
GlobalToneFX.exe --extract-presets      # 从本机客户端提取预设（--no-restore --no-launch --verbose）
GlobalToneFX.exe --watch-presets [秒]    # 半自动：监听参数文件变化并记录
GlobalToneFX.exe --list-presets         # 查看本地预设载入情况（数量 / 名称 / 参数）
GlobalToneFX.exe --dump-ncae [路径]      # 解码 .ncae 音效文件
GlobalToneFX.exe --enable-autostart     # 开自启
GlobalToneFX.exe --disable-autostart    # 关自启
```

## 混响的还原程度（实测数据）

用 `--measure-reverb` 做 Schroeder 反向积分测 T30：

| 频段 | 目标 | 实测 |
|---|---|---|
| 125 Hz | dtime | 0.98x |
| 500 Hz | dtime | 1.00x |
| 1 kHz | dtime | 1.00x |
| 2 kHz | dtime | 1.00x |
| 8 kHz | — | 0.84x（按 hfdamping 设计值提前衰减） |
| **中频均值** | **dtime** | **1.00x** |

实现要点：

- 每条延迟线的反馈增益 `g = 10^(-3·T/T60)`，T60 就是参数里的 `dtime`
- 反馈矩阵用归一化 Hadamard（酉矩阵，谱半径 1；用行归一化的混合矩阵会让谱半径 >1 而发散）
- `hfdamping` 先解释成「高频 T60 相对中频的倍数」，再**反解**出反馈低通系数，而不是把 0~10 直接当系数用
- `diffusion` 用 Schroeder 全通扩散器实现（幅度恒为 1，只打散相位，不影响衰减时间）
- `tc` 三段音调控制按 `curve 0/1/2 = 低架/峰/高架` 解释（据字段形态推断，未获官方确认）

## 诚实边界

1. **混响是自研 FDN 近似**，不是原厂算法。参数完整、衰减时长对齐，听感接近但不逐样本等价。
2. **全局生效需要装 Equalizer APO（管理员）**——本程序只生成配置，不装驱动。
3. **WASAPI 独占 / ASIO / 部分游戏**会绕过系统 APO，不生效（Windows 机制，非本程序问题）。
4. 机器上若同时装了其他音效驱动（Nahimic、Dolby、DTS 等），可能叠加或冲突，建议只留一个。
5. **预设提取依赖客户端界面**：自动模式在客户端改版后可能失效，请用 `--watch-presets` 兜底。

## 许可

代码 MIT。预设参数是使用者在自己机器上生成的运行时数据，不在本仓库内，也不在本许可范围内。
