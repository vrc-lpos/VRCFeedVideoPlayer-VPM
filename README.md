# VRC Feed Video Player (VPM)

VRChat UdonSharp 短视频刷屏播放池组件，支持 **VCC / ALCOM** 一键导入。

## 一键添加到 VCC / ALCOM

- **一键添加链接**：`vcc://vpm/addRepo?url=https://vrc-lpos.github.io/VRCFeedVideoPlayer-VPM/index.json`
- **VPM 源地址**：`https://vrc-lpos.github.io/VRCFeedVideoPlayer-VPM/index.json`

## 核心特性

1. **万能播放器绑定**：
   - `0 = BaseVRCVideoPlayer`（VRCAVProVideoPlayer / VRCUnityVideoPlayer）
   - `1 = ProTV (TVManager)`（通过 `IN_URL` + `_ChangeMedia`，并自动注册 `_TvMediaEnd` / `_TvVideoPlayerError` 监听）
   - `2 = 自定义 UdonBehaviour`（可自定义 `externalUrlVarName` 与 `externalPlayEventName`）
2. **10,000 固定槽位（零查询参数）**：
   - 编辑器一键烘焙 `https://api.kipfel.link/feed/0` ~ `https://api.kipfel.link/feed/9999`
   - 播放槽位严格不拼接 `?code=` 或 `?w=`
   - 遇 `502` / `404` 自动跳过下一条并支持连续失败退避
3. **公共大池 / 私人池短码无缝切换**：
   - 输入框（`VRCUrlInputField`）默认预填 `https://api.kipfel.link/feed/list?code=`
   - 用户只需粘贴短码回车即可拉取私人池；留空或仅保留前缀回车则自动拉取公共大池（支持全部 / 抖音 / B站 / A站）
4. **纯 `usv2` (`0x1E + 0x1F`) 扁平定长列表解析**：
   - 非 JSON，直接按 `\x1e` / `\x1f` 解析 `stride = 8` 条目流（`slotIndex`, `platform`, `itemId`, `duration`, `playCount`, `author`, `title`, `cover`）

## 快速上手

1. 通过 VCC / ALCOM 添加源并安装 `VRC Feed Video Player` (`com.vrc-lpos.feed-video-player`)。
2. 在 Unity 顶部菜单点击 `Tools -> VRC Feed Video Player -> 创建独立刷视频控制面板 (自动预烘焙 10000 槽位)`。
3. 在生成的 `FeedPoolPlayer` Inspector 中选择你的播放器类型并拖入对应播放器组件即可。
