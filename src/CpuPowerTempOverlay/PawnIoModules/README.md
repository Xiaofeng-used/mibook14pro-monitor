# Xiaomi TM2424 风扇模块

本目录保存 Xiaomi Book Pro 14（TM2424）双风扇转速读取模块：

- `XiaomiTm2424Fan.p`：与上游 [PawnIO.Modules 0.2.12](https://github.com/namazso/PawnIO.Modules/blob/0.2.12/XiaomiTm2424Fan.p) 完全一致的模块源码（LGPL-2.1-or-later），仅用于审阅，不参与构建。
- `XiaomiTm2424Fan.bin`：官方 [PawnIO.Modules 0.2.12](https://github.com/namazso/PawnIO.Modules/releases/tag/0.2.12) 发布包中由 PawnIO 官方密钥签名的模块，程序直接内嵌并交给 PawnIO 驱动加载。

`XiaomiTm2424Fan.bin` 由 4 字节签名长度（512）、512 字节签名和 6032 字节模块组成，其中模块部分与用本目录源码构建出的 `.amx` 逐字节一致。

- SHA-256：`23682C8A305EF93C21AEC7D51A7F23560A986A9D29BC585612FAB4E8A774ABBE`
- 发布包：`release_0_2_12.zip`，SHA-256 `09698897CE19B92F1043A2E322CFCF0B1FE823E0B576971B178A65244FB0AF9D`

不要重新生成或修改 `.bin`：PawnIO 正式驱动只加载由官方签名密钥签名的模块，自行构建的二进制会被拒绝。其他厂商机器、需要改动模块行为或调整 EC 访问范围时，请向 PawnIO.Modules 提交上游修改并等待官方发布，不要在本项目中替换为未签名模块。
