# MechCtrl EC 功能验证报告

**验证日期**：2026-10-28
**验证目标**：确认 C# + WinUI3 方案能否复刻 open-revo 的硬件控制能力
**验证机型**：MECHREVO Yaoshi15Pro Series GM5PQ0A

---

## 一、验证环境

| 项 | 值 |
|---|---|
| 机型 | MECHREVO Yaoshi15Pro Series GM5PQ0A |
| 主板 | MECHREVO GM5PQ0A |
| BIOS | N.1.04MRO11 (2024-08-08) |
| CPU | 13th Gen Intel Core i7-13700HX（16 核 24 线程） |
| GPU | NVIDIA GeForce RTX 4060 Laptop GPU（驱动 616.92） |
| EC 通道 | `\\.\ACPIDriver`（UWACPIDriver.sys，服务运行中） |
| OS | Windows（.NET 10.0.403 SDK） |

### 关键前提：管理员权限

`\\.\ACPIDriver` 需要管理员权限才能打开。工程 `app.manifest` 已声明 `requireAdministrator`。

---

## 二、EC 通道验证

### 2.1 IOCTL 契约

| 项 | 值 |
|---|---|
| 设备路径 | `\\.\ACPIDriver` |
| 读 IOCTL | `0x9C40A488`（输入 4 字节地址 → 输出 4 字节值） |
| 写 IOCTL | `0x9C40A48C`（输入 8 字节：地址 + 值） |
| 地址空间 | `0x0000` ~ `0x0FFF`（4096 字节） |

### 2.2 实测结果

```
可读 = 4096    非零 = 2034    失败 = 0
写入自检：0x0751  0x30 -> 写回 -> 0x30  一致=True
```

**结论**：EC 全地址空间可读，写入通道可用。C# 的 `P/Invoke` + `DeviceIoControl` 与 Rust 的 `winapi` 调用等价，无兼容问题。

---

## 三、能力矩阵（EC 自述）

| 能力 | 结果 | 依据 |
|---|---|---|
| 风扇强冷 | ✅ 支持 | SUPPORT1 (0x0765) bit7 = 1 |
| 尾部光带 | ❌ 不支持 | SUPPORT1 bit6 = 0 |
| Win 键锁 | ✅ 支持 | SUPPORT1 bit5 = 1 |
| Fn 锁 | ✅ 支持 | 同方平台默认 |
| 电池阈值 | ⚠️ 声明不支持 | SUPPORT2 (0x0766) bit6 = 0，但寄存器实测可写 |
| RGB 键盘 | ✅ 支持 | SUPPORT2 bit2 = 1 |
| 外置水冷 | ❌ 不支持 | AP_BIOS_BYTE bit7 = 0，WATER_COOLER_FLAG bit4 = 0 |

原始值：`SUPPORT1 = 0xA1`、`SUPPORT2 = 0x94`、`SUPPORT6 = 0xEC`

---

## 四、逐项功能验证

### 4.1 风扇转速读取 ✅

| 寄存器 | 地址 | 说明 |
|---|---|---|
| CPU 风扇高位 | 0x0464 | 组合为 `(high << 8) \| low` |
| CPU 风扇低位 | 0x0465 | |
| GPU 风扇高位 | 0x046C | **注意：与 open-revo 注释相反** |
| GPU 风扇低位 | 0x046B | |

实测：CPU 2921~4945 RPM、GPU 2725~4773 RPM，5 次采样数值连续变化，符合真实风扇行为。

### 4.2 风扇强冷 ✅ 完全可用

写入 `FAN_BOOST_CLAMP (0x0751)` 的 **bit6 (0x40)**：

```
关闭态：clamp=0x30  STATUS_BYTE=0x00  CPU=2933  GPU=2981
写入 0x70 后：
  #1 clamp=0x70  STATUS_BYTE=0x04  CPU=3093  GPU=2981
  #4 clamp=0x70  STATUS_BYTE=0x04  CPU=4687  GPU=4773
  #8 clamp=0x70  STATUS_BYTE=0x04  CPU=4945  GPU=4773
恢复 0x30 后：
  #1 clamp=0x30  STATUS_BYTE=0x00  CPU=4934  GPU=4773
  #3 clamp=0x30  STATUS_BYTE=0x00  CPU=2929  GPU=2981
```

**关键发现**：
- EC 会自动回写 `STATUS_BYTE (0x0768)` 的 **bit2 (0x04)** 作为确认信号，可作为硬件级验证依据
- `FAN_BOOST_CLAMP` 的低 4 位是 **Q-Key LED 色码**，不是风扇值：`0xA0`=绿(Office)、`0x00`=蓝(Balance)、`0x10`=红(Turbo)
- 因此修改强冷位时**必须保留低 4 位**，不能整体覆盖

### 4.3 功耗模式切换 ✅

| UI 模式 | MODE_INDEX | TRIGGER_BYTE | FAN_BOOST_CLAMP |
|---|---|---|---|
| Office (1) | 0x00 | 0x28 | 0xA0 |
| Balance (2) | 0x00 | 0x20 | 0x00 |
| Turbo (3) | 0x10 | 0x20 | 0x10 |

**关键发现**：
- `MODE_INDEX = 0x00` 同时代表 Office 和 Balance，靠 `TRIGGER_BYTE` 与 LED 色码区分
- `TRIGGER_BYTE` 是**一次性锁存器**，写完立即被 EC 清零，回读为 0 属正常
- `MODE_INDEX` 高 3 位 (bit7:5) 是 Logo 亮度，bit0 是 Logo 硬件支持位，修改时必须保留

### 4.4 功耗墙（PL1/PL2/PL4）✅ 可用，但有前置条件

**出厂表（只读）**：

| 模式 | PL1 | PL2 | PL4 | TCC |
|---|---|---|---|---|
| Office | 45W | 45W | 200W | 20° |
| Balance | 75W | 75W | 200W | 5° |
| Turbo | 140W | 165W | 250W | 5° |

**Custom 写入实测**：

```
首次尝试（未置位 APExist）：
  PL4 -> 0x8C  写入成功
  PL2 -> 0x41  写入成功
  PL1 -> 0x37  写入成功
  回读：PL1=0W PL2=0W PL4=0W   ← 全被 EC 清零

置位 APExist 后重试：
  AP_OEM_BYTE: 0x80 -> 0x81
  PL1=55W  PL2=65W  PL4=140W   ← 全部保持成功
```

**核心发现**：`AP_OEM_BYTE (0x0741)` 的 **bit0 (APExist)** 是写入功耗墙的硬性前置条件。未置位时 EC 接受写入但立即丢弃。这验证了 open-revo 源码中 `Assert APExist so motherboard grants control to userland` 注释的真实性。

**Custom 模式开启**：`CUSTOM_MODE (0x0706)` 写 `65` 开启，`64` 关闭。写入 PL 前需先开启，否则同样被丢弃。

**硬件安全约束**（必须遵守）：
- `PL1 ≤ PL2 ≤ PL4`
- `PL4 ≥ PL2 + 20W` —— 低于此值会触发 VRM 过流保护（BD PROCHOT），CPU 立即锁频至 0.54~0.60 GHz

### 4.5 电池阈值 ⚠️ 声明不支持但可写

```
EC 声明：SUPPORT2 bit6 = 0（不支持）
实测：BATTERY_LIMIT_UP (0x07B9) 60% -> 写入 80% -> 回读 80%  生效=True
```

**结论**：能力字节与实测矛盾。寄存器可写，但**是否真正阻止充电尚未验证**（需观察电池是否停止充电）。

当前值：`BATTERY_PROTECTION_MODE = 0x01`（LongLife）、`LIMIT_UP = 60%`、`LIMIT_DOWN = 0%`

### 4.6 温度 ✅

`MSAcpi_ThermalZoneTemperature` 可用：
- `ACPI\ThermalZone\ECTZ_0` → 69.1°C
- `ACPI\ThermalZone\TZ00_0` → 69.1°C

### 4.7 GPU 遥测 ✅

`nvidia-smi` 完全可用，延迟可接受：

```
型号      : NVIDIA GeForce RTX 4060 Laptop GPU
驱动      : 616.92
温度      : 59°C
利用率    : 39%
功耗      : 11.7 W
默认上限  : 115.0 W
最大上限  : 140.0 W
显存      : 1745 / 8188 MB
频率      : 555 / 6001 MHz
```

### 4.8 GPU 功耗墙 ❌ 两种途径都受限

**途径一：nvidia-smi**
```
nvidia-smi -pl 130
→ Changing power management limit is not supported in current scope for GPU: 00000000:01:00.0
```
笔记本 GPU 功耗由 EC/VBIOS 管控，驱动层不可直接改。

**途径二：EC 寄存器（open-revo WideCtgp 布局）**

| 寄存器 | 地址 | 本机值 | open-revo 期望 |
|---|---|---|---|
| DB_CTRL1 | 0x0743 | 0x00 | 0x07 / 0x05 |
| TGP_OFFSET | 0x0744 | 0x00 | 40（115-75） |
| DB_FLAG1 | 0x0745 | 0x00 | 0xFF（握手） |
| DB_WATTS1 | 0x0746 | 0x00 | 5~25 |
| DB_CTRL2 | 0x07C4 | 0x28 | — |
| DB_WATTS2 | 0x07D5 | 0xFF | — |

写入测试：`CTRL=0x07 FLAG=0xFF WATTS=15W` 回读保持成功，但 GPU 功耗无变化（11.7W → 11.8W）。

**结论**：GM5PQ0A 的 GPU 功耗寄存器布局与 open-revo 适配的机型（Jiaolong 16 Pro 等）**不同**，需重新逆向。

### 4.9 键盘灯效 ✅ 已完全破解

**现状**：
- EC 声明支持 RGB 键盘（SUPPORT2 bit2 = 1，实际读到 0xB4）
- 系统中**没有 ITE HID 设备**（VID_048D 不存在）
- 键盘是 PS/2 接口（`ACPI\MSFT0001`）
- 灯控走 **EC 直控**，不是 HID 总线

#### 之前失败的根本原因

只写 `BACKLIGHT_WHITE (0x078C)` **不会生效**。EC 把它当作暂存到 RAM，必须再写 `TRIGGER_BYTE (0x0767) |= 0x20` 才会推送到硬件 PWM。

`TRIGGER_BYTE` 的 `0x20` 位就是 `TRIGGER_RGB_KB`（键盘 RGB 锁存触发位）。这是唯一原因。

#### 完整协议（实测验证）

```
步骤 1：写 BACKLIGHT_WHITE (0x078C)
        bit1 清 0（启用供电）
        清高 4 位，设置亮度档位：0x30/0x50/0x70/0x90
步骤 2：写 TRIGGER_BYTE |= 0x20    ← 锁存 1
步骤 3：写 RGB_RED/GREEN/BLUE (0x0769/0x076A/0x076B)
        取值 0..50 刻度（不是 0..255）
步骤 4：写 TRIGGER_BYTE = (原值 & ~0x80) | 0x20   ← 清彩虹位 + 锁存 2
```

#### BACKLIGHT_WHITE 位语义

| 位 | 含义 |
|---|---|
| bit0 | 单色模式使能 |
| bit1 | **背光供电禁用**（1 = 关灯） |
| bit4 | 锁存提交标志，EC 会自动清除 |
| bit7:4 | 亮度档位 0x30/0x50/0x70/0x90（1~4 档） |
| bit7:0 | RGB 三通道 0..50 刻度 |

#### 实测结果

**亮度**（写入后 EC 自动清 bit4，回读比写入小 0x10）：

| 档位 | 写入 | 回读 | 肉眼效果 |
|---|---|---|---|
| 1 | 0x30 | 0x20 | 最暗 |
| 2 | 0x50 | 0x40 | 较暗 |
| 3 | 0x70 | 0x60 | 较亮 |
| 4 | 0x90 | 0x80 | 最亮 |

**颜色**（6 种全部正确）：

| 颜色 | RGB(255) | 写入刻度 | 回读 |
|---|---|---|---|
| 红 | 255,0,0 | 50,0,0 | 50,0,0 |
| 绿 | 0,255,0 | 0,50,0 | 0,50,0 |
| 蓝 | 0,0,255 | 0,0,50 | 0,0,50 |
| 黄 | 255,255,0 | 50,50,0 | 50,50,0 |
| 青 | 0,255,255 | 0,50,50 | 0,50,50 |
| 白 | 255,255,255 | 50,50,50 | 50,50,50 |

**结论**：4 档亮度 + 6 种颜色全部肉眼可见生效。

### 4.10 Q-Key 指示灯 ✅ 已破解

**现象**：切到 Custom 模式后，电源键旁的模式指示灯没有变白。

**根因**：`ApplyCustomMode` 漏写了白色 LED 控制，且置位时序不对。

#### 协议

白色 LED 由**两个独立寄存器各置一位**组合控制：

| 寄存器 | 位 | 值 |
|---|---|---|
| `AC_RECOVERY` (0x0726) | bit7 | 0x80 |
| `CAMERA_CUTOFF` (0x0727) | bit6 | 0x40 |

这两位复用寄存器，其余位分别是 AC 通电自启和摄像头硬件开关，**必须保留**：

```csharp
// 置位
ec.Write(0x0726, (byte)(ac  | 0x80));
ec.Write(0x0727, (byte)(cam | 0x40));

// 清除
ec.Write(0x0726, (byte)(ac  & ~0x80));
ec.Write(0x0727, (byte)(cam & ~0x40));
```

#### 时序要求（关键）

必须在 **`CUSTOM_MODE (0x0706)` 写 65 之后**置位才生效。实测：

| 时序 | 结果 |
|---|---|
| 先置白灯 → 再进 Custom | ❌ 不生效 |
| 先进 Custom → 再置白灯 | ✅ 生效 |

且锁存（`TRIGGER_BYTE |= 0x20`）后需要**再确认一次**，否则会被 EC 状态机回滚。open-revo 源码第 503 行有同样处理，注释为 "Re-confirm White Q-Key LED post-latch to guarantee hardware latch permanence"。

#### 完整 Custom 模式顺序

```
1. AP_OEM_BYTE |= 0x01           置 APExist
2. CUSTOM_MODE (0x0706) ← 65      开启自定义
3. Q-Key 白色 LED ← 置位          必须在第 2 步之后
4. MODE_INDEX |= 0x10             Custom 基于 Turbo 底座
5. PL4 → TCC → PL2 → PL1          先抬 PL4 保安全
6. TRIGGER_BYTE |= 0x20           锁存
7. Q-Key 白色 LED ← 再确认一次     防止 EC 回滚
```

退出 Custom 时（切回办公/平衡/狂暴）需要清除白色 LED，否则灯会一直是白的。

#### 与 Q-Key 色码的关系

`FAN_BOOST_CLAMP` 低 4 位本身也控制 Q-Key 颜色（0xA0=绿 / 0x00=蓝 / 0x10=红）。白色是独立的一套机制，不占用这个色码空间。



**现状**：
- EC 声明支持 RGB 键盘（SUPPORT2 bit2 = 1，实际读到 0xB4）
- 系统中**没有 ITE HID 设备**（VID_048D 不存在）
- 键盘是 PS/2 接口（`ACPI\MSFT0001`）
- 灯控走 **EC 直控**，不是 HID 总线

#### 之前失败的根本原因

只写 `BACKLIGHT_WHITE (0x078C)` **不会生效**。EC 把它当作暂存到 RAM，必须再写 `TRIGGER_BYTE (0x0767) |= 0x20` 才会推送到硬件 PWM。

`TRIGGER_BYTE` 的 `0x20` 位就是 `TRIGGER_RGB_KB`（键盘 RGB 锁存触发位）。这是唯一原因。

#### 完整协议（实测验证）

```
步骤 1：写 BACKLIGHT_WHITE (0x078C)
        bit1 清 0（启用供电）
        清高 4 位，设置亮度档位：0x30/0x50/0x70/0x90
步骤 2：写 TRIGGER_BYTE |= 0x20    ← 锁存 1
步骤 3：写 RGB_RED/GREEN/BLUE (0x0769/0x076A/0x076B)
        取值 0..50 刻度（不是 0..255）
步骤 4：写 TRIGGER_BYTE = (原值 & ~0x80) | 0x20   ← 清彩虹位 + 锁存 2
```

#### BACKLIGHT_WHITE 位语义

| 位 | 含义 |
|---|---|
| bit0 | 单色模式使能 |
| bit1 | **背光供电禁用**（1 = 关灯） |
| bit4 | 锁存提交标志，EC 会自动清除 |
| bit7:4 | 亮度档位 0x30/0x50/0x70/0x90（1~4 档） |
| bit7:0 | RGB 三通道 0..50 刻度 |

#### 实测结果

**亮度**（写入后 EC 自动清 bit4，回读比写入小 0x10）：

| 档位 | 写入 | 回读 | 肉眼效果 |
|---|---|---|---|
| 1 | 0x30 | 0x20 | 最暗 |
| 2 | 0x50 | 0x40 | 较暗 |
| 3 | 0x70 | 0x60 | 较亮 |
| 4 | 0x90 | 0x80 | 最亮 |

**颜色**（6 种全部正确）：

| 颜色 | RGB(255) | 写入刻度 | 回读 |
|---|---|---|---|
| 红 | 255,0,0 | 50,0,0 | 50,0,0 |
| 绿 | 0,255,0 | 0,50,0 | 0,50,0 |
| 蓝 | 0,0,255 | 0,0,50 | 0,0,50 |
| 黄 | 255,255,0 | 50,50,0 | 50,50,0 |
| 青 | 0,255,255 | 0,50,50 | 0,50,50 |
| 白 | 255,255,255 | 50,50,50 | 50,50,50 |

**结论**：4 档亮度 + 6 种颜色全部肉眼可见生效。灯效能力完全可用。

---

## 五、与 open-revo 的差异清单

| 项 | open-revo 假设 | 本机实测 | 影响 |
|---|---|---|---|
| 平台 | 同方 ACPI | 同方 ACPI ✅ | 一致 |
| POWER_STATUS (0x07CC) | bit0 = DC 接入 | 恒为 0x00 | ❌ 必须改用 `GetSystemPowerStatus` |
| GPU 风扇字节顺序 | SECOND_RPM_B1=高、B2=低 | 0x046C=高、0x046B=低 | 地址表注释相反 |
| FAN_BOOST_CLAMP 低 4 位 | 模式码 0xA0/0x00/0x10 | 实测一致 ✅ | 需保留低 4 位 |
| GPU DB 寄存器 | 0x0743~0x0746 有值 | 全为 0 | ❌ 布局不同 |
| 灯控通道 | ITE HID (VID_048D) | 无此设备，PS/2 键盘 → **EC 直控** | ⚠️ 走 EC，已验证可用 |
| APExist 前置条件 | 代码中有 assert | 实测确认必需 ✅ | 已验证 |

---

## 六、可行性结论

### 6.1 可完全复刻的功能（C# + WinUI3 无阻碍）

| 功能 | 状态 | 技术要点 |
|---|---|---|
| EC 读写 | ✅ | `CreateFileA` + `DeviceIoControl` P/Invoke |
| 风扇转速 | ✅ | 双通道 16 位组合 |
| 风扇强冷 | ✅ | bit6 + STATUS_BYTE bit2 回读确认 |
| 功耗模式 | ✅ | MODE_INDEX + TRIGGER_BYTE + LED 色码 |
| 功耗墙调校 | ✅ | 需 APExist + CUSTOM_MODE 前置 |
| Q-Key 白灯 | ✅ | AC_RECOVERY bit7 + CAMERA_CUTOFF bit6，须在 Custom 开启后置位 |
| 键盘背光 | ✅ | BACKLIGHT_WHITE + TRIGGER_BYTE 锁存 + RGB 0..50 |
| 温度 | ✅ | WMI MSAcpi_ThermalZoneTemperature |
| GPU 遥测 | ✅ | NVML DLL 直连（0.029ms，比 nvidia-smi 快 1800 倍） |
| 电池状态 | ✅ | GetSystemPowerStatus |

### 6.2 需额外工作的功能

| 功能 | 难度 | 说明 |
|---|---|---|
| GPU 功耗墙 | 高 | 需逆向 GM5PQ0A 的 EC 寄存器布局 |
| 电池阈值生效性 | 低 | 需长时间观察充电行为 |

### 6.3 架构建议

1. **寄存器表必须可配置**：不能硬编码 open-revo 的地址表，本机已发现至少 2 处不匹配。建议沿用其 `ec_registry.json` 思路，按 DMI 匹配加载。
2. **APExist 必须前置**：任何写入类操作前先检查并置位 `AP_OEM_BYTE bit0`。
3. **电源状态用 Windows API**：EC 的 POWER_STATUS 不可靠。
4. **保留位必须保护**：`MODE_INDEX` 高 3 位、`FAN_BOOST_CLAMP` 低 4 位、`BATTERY_PROTECTION_MODE` 的 touchpad 位。
5. **安全约束硬编码在写入层**：`PL4 ≥ PL2 + 20W` 这类约束必须在代码里强制，不能只靠 UI 限制。
6. **写完必须锁存**：EC 的多数写入只进 RAM，需 `TRIGGER_BYTE` 对应位触发才推送硬件。背光用 `0x20`（TRIGGER_RGB_KB），灯带用 `0x02`（TRIGGER_LIGHTBAR）。风扇强冷直接生效，无需锁存。

---

## 七、工程产物

```
E:\Code\mechctrl\src\
├── MechCtrl.Hardware\              硬件抽象层（可复用）
│   ├── EcTransport.cs              EC 读写 + RMW + 批量
│   ├── EcRegisters.cs              寄存器地址表
│   ├── HardwareIdentity.cs         DMI 识别 + 能力矩阵
│   ├── PowerTelemetry.cs           功耗遥测
│   ├── SystemPowerInfo.cs          Windows 电源 API
│   └── SystemTelemetry.cs          GPU/CPU/温度
├── MechCtrl.EcProbe\               WinUI3 验证台
│   ├── MainWindow.xaml             6 个功能页
│   └── app.manifest                requireAdministrator
├── MechCtrl.EcProbe.Cli\           命令行验证工具
│   ├── Probe.cs                    全量探测
│   ├── Backlight.cs                背光寄存器操作
│   ├── BacklightLab.cs             人工标定实验
│   └── GpuProbe.cs                 GPU 功耗探测
└── MechCtrl.Burn\                  压测工具
```

### 运行方式

```powershell
# WinUI3 界面（需管理员）
E:\Code\mechctrl\src\MechCtrl.EcProbe\bin\Debug\net10.0-windows10.0.26100.0\win-x64\MechCtrl.EcProbe.exe

# 命令行全量探测
E:\Code\mechctrl\src\MechCtrl.EcProbe.Cli\bin\Debug\net10.0-windows10.0.26100.0\MechCtrl.EcProbe.Cli.exe all

# 背光人工标定（交互式）
E:\Code\mechctrl\src\MechCtrl.EcProbe.Cli\背光标定实验.bat
```

---

## 八、遗留状态

验证过程中修改并保留的寄存器：

| 寄存器 | 原值 | 当前值 | 说明 |
|---|---|---|---|
| AP_OEM_BYTE (0x0741) | 0x80 | **0x80** | APExist 必须保持 0，否则物理按键失效（见 9.4） |
| Custom TCC (0x0786) | 0x00 | 0x00 | 已清零 |

其余均已恢复：`MODE_INDEX=0x00`（Balance）、`CUSTOM_MODE=0x40`（关闭）、`FAN_BOOST_CLAMP=0x20`、`PL1/PL2/PL4=0`、`BATTERY_LIMIT_UP=60%`。

> **重要**：`AP_OEM_BYTE` 的 bit0（APExist）是物理 Q-Key 的屏蔽开关。置位后按键完全失效，灯也不再响应。任何需要保留物理按键功能的场景都必须让它保持 0。

---

## 九、Q-Key 四档循环接管（2026-10-28 最终结论）

这一节记录整个项目里最难的一个点。此前多次排查得出的结论**全部是错的**，最终通过把 open-revo 本体带 `--debug` 编译运行、拿它的真实日志和 EC 状态做基准，才定位到真正的机制。

### 9.1 结论先行

**Q-Key 按键走 WMI 事件通道，且必须先置位 APExist 才能收到事件。**

| 项目 | 最终结论 |
|---|---|
| WMI 事件 | **完全可用**，事件码 176 (QKEY_MODESWITCH) |
| 按键信号源 | `AcpiTest_EventULong` 的 `ULong` 属性 |
| APExist (0x0741 bit0) | **决定按键走哪条通道的开关**，不是屏蔽开关 |
| 能否写 EC 接管 | **能**，open-revo 就是这么做的 |
| 四档实现 | WMI 事件驱动，真实四档，自定义档位可持久化 |

### 9.2 三个被推翻的错误结论

| 曾经的结论 | 实际情况 |
|---|---|
| 「WMI 通道进入不可恢复故障态，只能重启」 | 通道一直是好的。故障是我自己的 COM 编组错误 + 线程未初始化 COM |
| 「APExist 置位会屏蔽物理按键」 | APExist 置位后按键**照常工作**，只是改走 WMI 投递，EC 色码不再变化 |
| 「按键信号只能读 EC 色码」 | 色码是 APExist=0 时 EC 固件的自主行为；置位后按键走 WMI |

### 9.3 APExist 的真实语义（核心发现）

这是整件事的钥匙。`AP_OEM (0x0741)` bit0 控制按键事件的去向：

| APExist | 按键行为 | EC 色码 | WMI 事件 |
|---|---|---|---|
| **0** (0x80) | EC 固件自己处理 | 会变化 `0x20→0xA0→0x30` | **不发** |
| **1** (0x81) | EC 交给操作系统 | **不变** | **发 176** |

**对照实验（关键证据）：**

```
APExist=0x80 时按 3 下 → WMI 收到 0 个事件，CLAMP 0x00→0xA0→0x30→0x20
APExist=0x81 时按 3 下 → WMI 收到 3 个事件，CLAMP 恒 0xA0 不变
```

open-revo 的做法是：启动时立即置位 APExist，之后**完全依赖 WMI 事件**，从不读色码。这解释了两件事：

1. 为什么 open-revo 能实现真实四档——它不看色码，自己维护软件状态机
2. 为什么我早期置位 APExist 后「按键失效」——按键没失效，是我在用色码检测，而色码不再变化了

### 9.4 原生 COM 与 .NET 的选择

open-revo 用原生 COM（`IWbemServices::ExecNotificationQuery` + `IEnumWbemClassObject::Next(1000ms)`）。我尝试用 C# P/Invoke 复刻，`ConnectServer` 返回 `0x80041064`（编组错误），未能跑通。

**.NET 的 `ManagementEventWatcher` 完全够用**，实测稳定。唯一必须注意的是：

> **承载订阅的线程必须初始化 COM（MTA）。**
> 手工 `new Thread(...)` 创建的线程默认 `ApartmentState.Unknown`，WMI 事件会静默投递失败。
> 必须 `thread.SetApartmentState(ApartmentState.MTA)`。

这是「同一份代码在主线程能收到、后台线程收不到」的真正原因。

### 9.5 四档 EC 写入序列（逐条对齐 open-revo）

寄存器地址（从 open-revo 构建产物 `generated_vault.rs` 的 XOR 密钥 `0x5A3C` / `0x7E` 解出）：

| 名称 | 地址 | 掩码 |
|---|---|---|
| `AP_OEM` | 0x0741 | bit0 = APExist |
| `FAN_BOOST_CLAMP` | 0x0751 | bit6 风扇强冷，bit4 SuperPerf |
| `MODE_INDEX` | 0x07AB | 低 5 位模式码 |
| `CUSTOM_MODE` | 0x0706 | 0x40 关闭 / 0x41 自定义 |
| `TRIGGER_BYTE` | 0x0767 | bit4 USB 充电，低 4 位触发 |
| `TURBO_TRIGGER` | 0x045B | 0x01 = 静音标志 |
| `AC_RECOVERY` | 0x0726 | bit7 = Q-Key 白灯 |
| `CAMERA_CUTOFF` | 0x0727 | bit6 = Q-Key 白灯 |
| `CUSTOM_PL1` | 0x0783 | 瓦数 |
| `CUSTOM_PL2` | 0x0784 | 瓦数 |
| `CUSTOM_PL4` | 0x0785 | 瓦数 |
| `CUSTOM_TCC` | 0x0786 | 0x80 \| 偏移 |
| `FAN_RAMP_RATE` | 0x0787 | 0x83 平滑 / 0x00 即时 |
| `FAN_ISOLATED` | 0x07C5 | bit7 自定义风扇表 |
| `BACKLIGHT_WHITE` | 0x078C | bit4 |

**四档写入序列：**

| 档位 | CLAMP | MODE | TRIGGER | TURBO | CUSTOM | 白灯 |
|---|---|---|---|---|---|---|
| 办公 | 0xA0 | 0x00 | 0x28 | 0x01 | 0x40 | 关 |
| 平衡 | 0x00 | 0x00 | 0x20 | 0x00 | 0x40 | 关 |
| 狂暴 | 0x10 | 0x10 | 0x20 | 0x00 | 0x40 | 关 |
| 自定义 | 0x10 | 0x10 | 0x20 | 0x00 | **0x41** | **开** |

自定义档额外写入 PL1/PL2/PL4/TCC，并清 `BACKLIGHT_WHITE` bit4，最后再置一次白灯（open-revo 注释称为「latch permanence」）。

### 9.6 实测验证结果

**用 open-revo 本体做的基准（`open-revo.exe --debug`）：**

```
[WMI_LISTENER] Native AcpiTest_EventULong subscription active and listening
[WMI_LISTENER] Raw ACPI Event received: 176
[WMI_LISTENER] Q-Key pressed (scancode: 176)! Cycling mode: 4 -> 1 (is_dc: true)
[WMI_LISTENER] Q-Key pressed (scancode: 176)! Cycling mode: 1 -> 2
[WMI_LISTENER] Q-Key pressed (scancode: 176)! Cycling mode: 2 -> 3
[WMI_LISTENER] Q-Key pressed (scancode: 176)! Cycling mode: 3 -> 4
[WMI_LISTENER] Q-Key debounced (elapsed < 500ms)
```

每按一次产生 1~2 个事件，第二个按 500ms 去抖丢弃。`config.json` 持久化为 `power_mode=4`。

**open-revo 处于自定义模式时的 EC 快照：**

```
CLAMP=0x00  MODE=0x10  CUSTOM=0x41  TRIGGER=0x00
TURBO=0x00  AP_OEM=0x81  AC_REC=0x80  CAMERA=0x60
```

**本项目实现的实测日志（连续 10 次按键，无丢失）：**

```
[17:54:41]    APExist 已置位（按键事件交由 WMI 投递）
[17:54:41]    WMI 订阅已建立（第 1 次）
[17:55:55]    Q-Key code=176  平衡 → 狂暴  (DC=True)
[17:55:56]    Q-Key code=176  狂暴 → 自定义  (DC=True)
[17:55:57]    Q-Key code=176  自定义 → 办公  (DC=True)
[17:55:58]    Q-Key code=176  办公 → 平衡  (DC=True)
...
[17:56:03]    Q-Key code=176  狂暴 → 自定义  (DC=True)
```

**持久化验证：**

```json
{ "power_mode": 4, "power_mode_ac": 4 }
```

重启进程后日志显示 `起始模式: 自定义`，持久化正确恢复。

**EC 终态与 open-revo 基准逐项一致：**

```
CLAMP=0x10  MODE=0x10  CUSTOM=0x41  AP_OEM=0x81  AC_REC=0x80  CAMERA=0x60
```

### 9.7 电源状态分支

与 open-revo 一致：

- AC 供电 或 `unlock_battery_power_limit` → 四档循环 `1→2→3→4→1`
- 纯电池供电 → 严格限制在 `1 ↔ 2`（办公 ↔ 平衡）

### 9.8 实现位置

| 文件 | 职责 |
|---|---|
| `src/MechCtrl.Hardware/AcpiKeyListener.cs` | WMI 订阅与事件分发（MTA 线程） |
| `src/MechCtrl.Hardware/QKeyModeController.cs` | 四档状态机 + EC 写入序列 |
| `src/MechCtrl.Hardware/EcRegisters.cs` | 寄存器地址表 |
| `src/MechCtrl.EcProbe.Cli/QKeyDaemon.cs` | 独立验证用常驻进程 |
| `src/MechCtrl.EcProbe.Cli/EcDump.cs` / `EcReset.cs` | EC 快照与复位工具 |

### 9.9 排查教训

1. **不要凭单次现象下结论。** 「WMI 坏了」这个结论让排查偏离了整整一个阶段，实际只是线程 COM 未初始化。
2. **有参考实现时，先让它跑起来当基准。** 把 open-revo 编译出来带 `--debug` 运行，一次就拿到了完整的事件码、循环逻辑、EC 序列和持久化格式，比反复猜测高效得多。
3. **寄存器地址要交叉验证。** 早期把 PL1/PL2/PL4/TCC 的地址标签写错了位置，靠对比 open-revo 的构建产物才纠正。
4. **对照实验要单一变量。** APExist 的语义就是靠「只改这一个 bit，各按 3 下」确定的。
