using System;
using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.SDK3.StringLoading;
using VRC.SDK3.Video.Components.Base;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common.Interfaces;

namespace VrcLpos.FeedVideoPlayer
{
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class FeedPoolPlayer : UdonSharpBehaviour
    {
        [Header("播放器绑定 (0=VRC原生, 1=ProTV, 2=自定义UdonBehaviour)")]
        [Tooltip("0: BaseVRCVideoPlayer (AVPro/UnityVideo)\n1: ProTV (TVManager)\n2: 自定义 UdonBehaviour")]
        public int playerMode = 0;

        [Tooltip("playerMode=0 时绑定 VRCAVProVideoPlayer 或 VRCUnityVideoPlayer")]
        public BaseVRCVideoPlayer videoPlayer;

        [Tooltip("playerMode=1(ProTV TVManager) 或 2(自定义播放器) 时绑定目标 UdonBehaviour")]
        public UdonBehaviour externalPlayer;

        [Tooltip("外部播放器接收 VRCUrl 的变量名 (ProTV 默认 IN_URL)")]
        public string externalUrlVarName = "IN_URL";

        [Tooltip("外部播放器触发切源的事件名 (ProTV 默认 _ChangeMedia)")]
        public string externalPlayEventName = "_ChangeMedia";

        [Header("房间同步 & 自动播放")]
        [Tooltip("勾选=全房同步播放同一条；取消=每人本地独立刷视频")]
        public bool syncToRoom = true;

        [Tooltip("启动时自动拉取列表并开播")]
        public bool autoPlayOnStart = true;

        [Tooltip("列表拉取成功后自动播放第一条")]
        public bool autoPlayOnListLoaded = true;

        [Header("固定槽位 URL (0..9999，禁止拼接 ?code= 或 ?w=)")]
        public VRCUrl[] slotUrls;

        [Header("列表接口配置 (usv2 0x1E+0x1F 协议)")]
        [Tooltip("0=全部, 1=抖音, 2=B站, 3=A站")]
        public VRCUrl[] publicListUrls;

        [Tooltip("默认预填在输入框中的私人池前缀，用户只需粘贴短码")]
        public string privateListPrefix = "https://api.kipfel.link/feed/list?code=";

        [Header("UI 控件 (可选)")]
        public VRCUrlInputField feedInput;
        public TMP_Text titleText;
        public TMP_Text authorText;
        public TMP_Text metaText;
        public TMP_Text statusText;

        [Header("容错与退避")]
        [Tooltip("502/404 单条失效时自动跳下一条的延迟(秒)")]
        public float retryDelaySeconds = 1.5f;

        [Tooltip("连续失败达到此次数后进入长退避(10秒)")]
        public int maxConsecutiveErrors = 10;

        [UdonSynced] public int currentSlotIndex = 0;
        [UdonSynced] public int syncedListCursor = 0;

        private int platformIndex = 0;
        private string activeCode = "";
        private int listCount = 0;
        private int listCursor = 0;

        private int[] itemSlotIndices;
        private string[] itemPlatforms;
        private string[] itemIds;
        private string[] itemDurations;
        private string[] itemPlayCounts;
        private string[] itemAuthors;
        private string[] itemTitles;
        private string[] itemCovers;

        private int consecutiveErrors = 0;
        private bool isSwitching = false;
        private bool isLoadingList = false;
        private string statusMessage = "就绪";

        private void Start()
        {
            if (feedInput != null && string.IsNullOrEmpty(feedInput.text))
            {
                feedInput.text = privateListPrefix;
            }

            if (playerMode == 1 && externalPlayer != null)
            {
                externalPlayer.SetProgramVariable("IN_LISTENER", this);
                externalPlayer.SendCustomEvent("_RegisterListener");
            }

            UpdateUI();

            if (autoPlayOnStart)
            {
                RefreshList();
            }
        }

        // ==================== 输入框与池切换 ====================

        public void OnFeedInputSubmit()
        {
            RestorePrefixIfEmpty();
            RefreshList();
        }

        public void OnInputEndEdit()
        {
            RestorePrefixIfEmpty();
        }

        private void RestorePrefixIfEmpty()
        {
            if (feedInput == null) return;
            string raw = feedInput.text;
            if (raw == null || string.IsNullOrEmpty(raw.Trim()))
            {
                feedInput.text = privateListPrefix;
            }
        }

        public void ClearToPublicPool()
        {
            if (feedInput != null)
            {
                feedInput.text = privateListPrefix;
            }
            RefreshList();
        }

        public void SetPlatformAll() { platformIndex = 0; RefreshList(); }
        public void SetPlatformDouyin() { platformIndex = 1; RefreshList(); }
        public void SetPlatformBilibili() { platformIndex = 2; RefreshList(); }
        public void SetPlatformAcfun() { platformIndex = 3; RefreshList(); }

        public void RefreshList()
        {
            if (isLoadingList) return;

            VRCUrl targetListUrl = ResolveListUrl();
            if (targetListUrl == null || string.IsNullOrEmpty(targetListUrl.Get()))
            {
                statusMessage = "列表 URL 未配置";
                UpdateUI();
                return;
            }

            isLoadingList = true;
            statusMessage = HasPrivateShortCode() ? "正在加载私人池..." : "正在加载公共大池...";
            UpdateUI();
            VRCStringDownloader.LoadUrl(targetListUrl, (IUdonEventReceiver)this);
        }

        private bool HasPrivateShortCode()
        {
            if (feedInput == null) return false;
            string txt = feedInput.text;
            if (txt == null) return false;
            txt = txt.Trim();
            if (string.IsNullOrEmpty(txt)) return false;
            if (txt == privateListPrefix) return false;
            if (txt.StartsWith(privateListPrefix))
            {
                return txt.Length > privateListPrefix.Length;
            }
            return txt.StartsWith("https://") || txt.StartsWith("http://");
        }

        private VRCUrl ResolveListUrl()
        {
            if (HasPrivateShortCode() && feedInput != null)
            {
                VRCUrl inputUrl = feedInput.GetUrl();
                if (inputUrl != null && !string.IsNullOrEmpty(inputUrl.Get()))
                {
                    return inputUrl;
                }
            }

            if (publicListUrls != null && publicListUrls.Length > 0)
            {
                int idx = platformIndex;
                if (idx < 0 || idx >= publicListUrls.Length) idx = 0;
                return publicListUrls[idx];
            }

            return null;
        }

        // ==================== usv2 (0x1E + 0x1F) 列表解析 ====================

        public override void OnStringLoadSuccess(IVRCStringDownload result)
        {
            isLoadingList = false;
            if (result == null || string.IsNullOrEmpty(result.Result))
            {
                listCount = 0;
                statusMessage = "列表响应为空";
                UpdateUI();
                return;
            }

            string[] parts = result.Result.Split('\x1e');
            if (parts.Length == 0)
            {
                listCount = 0;
                statusMessage = "列表协议格式错误";
                UpdateUI();
                return;
            }

            string[] header = parts[0].Split('\x1f');
            if (header.Length < 4 || header[0] != "usv2")
            {
                listCount = 0;
                statusMessage = "非 usv2 协议响应";
                UpdateUI();
                return;
            }

            activeCode = header[1];
            int parsedCount = 0;
            int stride = 0;
            if (!int.TryParse(header[2], out parsedCount) || !int.TryParse(header[3], out stride) || stride < 8)
            {
                listCount = 0;
                statusMessage = "列表头解析失败";
                UpdateUI();
                return;
            }

            if (parsedCount <= 0 || parts.Length < 2 || string.IsNullOrEmpty(parts[1]))
            {
                listCount = 0;
                statusMessage = string.IsNullOrEmpty(activeCode) ? "公共大池暂无视频" : ("私人池 [" + activeCode + "] 为空");
                UpdateUI();
                return;
            }

            string[] fields = parts[1].Split('\x1f');
            int maxRows = fields.Length / stride;
            if (parsedCount > maxRows) parsedCount = maxRows;

            itemSlotIndices = new int[parsedCount];
            itemPlatforms = new string[parsedCount];
            itemIds = new string[parsedCount];
            itemDurations = new string[parsedCount];
            itemPlayCounts = new string[parsedCount];
            itemAuthors = new string[parsedCount];
            itemTitles = new string[parsedCount];
            itemCovers = new string[parsedCount];

            for (int i = 0; i < parsedCount; i++)
            {
                int baseIdx = i * stride;
                int slotIdx = 0;
                int.TryParse(fields[baseIdx + 0], out slotIdx);
                itemSlotIndices[i] = slotIdx;
                itemPlatforms[i] = fields[baseIdx + 1];
                itemIds[i] = fields[baseIdx + 2];
                itemDurations[i] = fields[baseIdx + 3];
                itemPlayCounts[i] = fields[baseIdx + 4];
                itemAuthors[i] = fields[baseIdx + 5];
                itemTitles[i] = fields[baseIdx + 6];
                itemCovers[i] = fields[baseIdx + 7];
            }

            listCount = parsedCount;
            listCursor = 0;
            consecutiveErrors = 0;
            statusMessage = string.IsNullOrEmpty(activeCode)
                ? ("公共大池 · 共 " + listCount + " 条")
                : ("私人池 [" + activeCode + "] · 共 " + listCount + " 条");
            UpdateUI();

            if (autoPlayOnListLoaded && listCount > 0)
            {
                PlayCursor(0);
            }
        }

        public override void OnStringLoadError(IVRCStringDownload result)
        {
            isLoadingList = false;
            statusMessage = "列表拉取失败 (" + (result != null ? result.ErrorCode.ToString() : "Net") + ")";
            UpdateUI();
        }

        // ==================== 播放控制与万能绑定 ====================

        public void PlayNext()
        {
            if (slotUrls == null || slotUrls.Length == 0) return;
            if (listCount > 0)
            {
                int nextCursor = (listCursor + 1) % listCount;
                PlayCursor(nextCursor);
            }
            else
            {
                int nextSlot = (currentSlotIndex + 1) % slotUrls.Length;
                DispatchSlot(nextSlot, 0);
            }
        }

        public void PlayPrev()
        {
            if (slotUrls == null || slotUrls.Length == 0) return;
            if (listCount > 0)
            {
                int prevCursor = (listCursor - 1 + listCount) % listCount;
                PlayCursor(prevCursor);
            }
            else
            {
                int prevSlot = (currentSlotIndex - 1 + slotUrls.Length) % slotUrls.Length;
                DispatchSlot(prevSlot, 0);
            }
        }

        public void PlayCursor(int cursor)
        {
            if (listCount <= 0 || itemSlotIndices == null) return;
            if (cursor < 0 || cursor >= listCount) cursor = 0;
            listCursor = cursor;
            int slotIdx = itemSlotIndices[cursor];
            DispatchSlot(slotIdx, cursor);
        }

        private void DispatchSlot(int slotIdx, int cursor)
        {
            if (slotUrls == null || slotUrls.Length == 0) return;
            if (slotIdx < 0 || slotIdx >= slotUrls.Length)
            {
                slotIdx = 0;
            }

            if (syncToRoom)
            {
                if (!Networking.IsOwner(gameObject))
                {
                    Networking.SetOwner(Networking.LocalPlayer, gameObject);
                }
                currentSlotIndex = slotIdx;
                syncedListCursor = cursor;
                RequestSerialization();
            }
            else
            {
                currentSlotIndex = slotIdx;
                syncedListCursor = cursor;
            }

            LoadSlotUrl(slotIdx);
        }

        public override void OnDeserialization()
        {
            if (!syncToRoom) return;
            listCursor = syncedListCursor;
            LoadSlotUrl(currentSlotIndex);
        }

        private void LoadSlotUrl(int slotIdx)
        {
            if (slotUrls == null || slotIdx < 0 || slotIdx >= slotUrls.Length) return;
            VRCUrl url = slotUrls[slotIdx];
            if (url == null || string.IsNullOrEmpty(url.Get())) return;

            isSwitching = false;
            UpdateUI();

            if (playerMode == 0)
            {
                if (videoPlayer != null)
                {
                    videoPlayer.LoadURL(url);
                }
            }
            else if (externalPlayer != null)
            {
                externalPlayer.SetProgramVariable(externalUrlVarName, url);
                externalPlayer.SendCustomEvent(externalPlayEventName);
            }
        }

        // ==================== 播放器回调 (BaseVRCVideoPlayer + ProTV) ====================

        public override void OnVideoReady()
        {
            HandleMediaReady();
            if (playerMode == 0 && videoPlayer != null)
            {
                videoPlayer.Play();
            }
        }

        public override void OnVideoEnd()
        {
            HandleMediaEnd();
        }

        public override void OnVideoError(VideoError videoError)
        {
            HandleMediaError();
        }

        // ProTV 监听回调
        public void _TvMediaReady()
        {
            HandleMediaReady();
        }

        public void _TvMediaEnd()
        {
            HandleMediaEnd();
        }

        public void _TvVideoPlayerError()
        {
            HandleMediaError();
        }

        private void HandleMediaReady()
        {
            consecutiveErrors = 0;
            isSwitching = false;
        }

        private void HandleMediaEnd()
        {
            consecutiveErrors = 0;
            isSwitching = false;
            PlayNext();
        }

        private void HandleMediaError()
        {
            if (isSwitching) return;
            isSwitching = true;
            consecutiveErrors++;

            float delay = retryDelaySeconds;
            if (consecutiveErrors >= maxConsecutiveErrors)
            {
                delay = 10f;
                consecutiveErrors = 0;
            }

            statusMessage = "槽位 #" + currentSlotIndex + " 失效，正在自动跳过...";
            UpdateUI();
            SendCustomEventDelayedSeconds(nameof(PlayNext), delay);
        }

        // ==================== UI 刷新 ====================

        private void UpdateUI()
        {
            if (listCount > 0 && listCursor >= 0 && listCursor < listCount && itemTitles != null)
            {
                string plat = FormatPlatform(itemPlatforms[listCursor]);
                if (titleText != null) titleText.text = "[" + plat + "] " + itemTitles[listCursor];
                if (authorText != null) authorText.text = "@" + itemAuthors[listCursor];
                if (metaText != null)
                {
                    metaText.text = "第 " + (listCursor + 1) + "/" + listCount + " 条 · 槽位 #"
                        + itemSlotIndices[listCursor] + " · 播放 " + itemPlayCounts[listCursor]
                        + " · " + itemDurations[listCursor] + "s";
                }
            }
            else
            {
                if (titleText != null) titleText.text = "等待列表加载...";
                if (authorText != null) authorText.text = "";
                if (metaText != null) metaText.text = "槽位 #" + currentSlotIndex;
            }

            if (statusText != null)
            {
                statusText.text = statusMessage;
            }
        }

        private string FormatPlatform(string raw)
        {
            if (raw == "douyin") return "抖音";
            if (raw == "bilibili") return "B站";
            if (raw == "acfun") return "A站";
            return raw;
        }
    }
}
