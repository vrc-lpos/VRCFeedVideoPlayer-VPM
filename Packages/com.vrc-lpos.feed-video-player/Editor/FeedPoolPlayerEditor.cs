using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRC.Udon;
using VrcLpos.FeedVideoPlayer;

namespace VrcLpos.FeedVideoPlayer.Editor
{
    [CustomEditor(typeof(FeedPoolPlayer))]
    public class FeedPoolPlayerEditor : UnityEditor.Editor
    {
        private const int DefaultSlotCount = 10000;
        private const string SlotPrefix = "https://api.kipfel.link/feed/";
        private static readonly string[] PublicListUrls =
        {
            "https://api.kipfel.link/feed/list",
            "https://api.kipfel.link/feed/list?platform=douyin",
            "https://api.kipfel.link/feed/list?platform=bilibili",
            "https://api.kipfel.link/feed/list?platform=acfun"
        };

        private static readonly string[] PlayerModeLabels =
        {
            "0 - VRC 原生 (BaseVRCVideoPlayer / AVPro)",
            "1 - ProTV (TVManager)",
            "2 - 自定义 UdonBehaviour"
        };

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            FeedPoolPlayer player = (FeedPoolPlayer)target;

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("VRC Feed Video Player (刷视频播放池)", EditorStyles.boldLabel);

            SerializedProperty modeProp = serializedObject.FindProperty("playerMode");
            modeProp.intValue = EditorGUILayout.Popup("播放器类型", modeProp.intValue, PlayerModeLabels);

            if (modeProp.intValue == 0)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("videoPlayer"), new GUIContent("VRC 播放器组件"));
            }
            else
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("externalPlayer"), new GUIContent(modeProp.intValue == 1 ? "ProTV TVManager" : "目标 UdonBehaviour"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("externalUrlVarName"), new GUIContent("URL 变量名"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("externalPlayEventName"), new GUIContent("切源事件名"));
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("syncToRoom"), new GUIContent("全房同步"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("autoPlayOnStart"), new GUIContent("启动自动拉取列表"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("autoPlayOnListLoaded"), new GUIContent("列表加载后自动开播"));

            EditorGUILayout.Space(6);
            SerializedProperty slotsProp = serializedObject.FindProperty("slotUrls");
            SerializedProperty pubProp = serializedObject.FindProperty("publicListUrls");
            EditorGUILayout.HelpBox(
                $"固定槽位数组: {(slotsProp != null ? slotsProp.arraySize : 0)} / {DefaultSlotCount} 个\n" +
                $"公共大池接口: {(pubProp != null ? pubProp.arraySize : 0)} / {PublicListUrls.Length} 个",
                MessageType.Info);

            if (GUILayout.Button("一键烘焙 10,000 个固定槽位 & 公共列表 URL", GUILayout.Height(30)))
            {
                BakeAllUrls(player);
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("privateListPrefix"), new GUIContent("私人池默认前缀"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("feedInput"), new GUIContent("短码输入框 (VRCUrlInputField)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("titleText"), new GUIContent("标题文本"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("authorText"), new GUIContent("作者文本"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("metaText"), new GUIContent("信息文本"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("statusText"), new GUIContent("状态文本"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("retryDelaySeconds"), new GUIContent("失效跳过延迟(秒)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("maxConsecutiveErrors"), new GUIContent("连续失败退避阈值"));

            serializedObject.ApplyModifiedProperties();
        }

        public static void BakeAllUrls(FeedPoolPlayer player)
        {
            if (player == null) return;
            Undo.RecordObject(player, "Bake Feed Video Player 10,000 Slot URLs");

            var slots = new VRCUrl[DefaultSlotCount];
            for (int i = 0; i < DefaultSlotCount; i++)
            {
                slots[i] = new VRCUrl(SlotPrefix + i);
            }
            player.slotUrls = slots;

            var pub = new VRCUrl[PublicListUrls.Length];
            for (int i = 0; i < PublicListUrls.Length; i++)
            {
                pub[i] = new VRCUrl(PublicListUrls[i]);
            }
            player.publicListUrls = pub;
            player.privateListPrefix = "https://api.kipfel.link/feed/list?code=";

            EditorUtility.SetDirty(player);
            Debug.Log($"[VRCFeedVideoPlayer] 已成功烘焙 {DefaultSlotCount} 个固定槽位 URL 与 {PublicListUrls.Length} 个公共列表 URL。");
        }

        [MenuItem("Tools/VRC Feed Video Player/创建独立刷视频控制面板 (自动预烘焙 10000 槽位)", false, 10)]
        public static void CreateFeedControlPanel()
        {
            GameObject root = new GameObject("VRCFeedVideoPlayer_Panel");
            Undo.RegisterCreatedObjectUndo(root, "Create VRC Feed Video Player Panel");

            FeedPoolPlayer poolPlayer = root.AddComponent<FeedPoolPlayer>();
            BakeAllUrls(poolPlayer);

            // 创建 WorldSpace Canvas
            GameObject canvasGo = new GameObject("Canvas");
            canvasGo.transform.SetParent(root.transform, false);
            Canvas canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvasGo.AddComponent<CanvasScaler>();
            canvasGo.AddComponent<GraphicRaycaster>();
            canvasGo.AddComponent<VRCUiShape>();

            RectTransform canvasRect = canvasGo.GetComponent<RectTransform>();
            canvasRect.sizeDelta = new Vector2(900f, 520f);
            canvasRect.localScale = Vector3.one * 0.002f;

            Image bg = canvasGo.AddComponent<Image>();
            bg.color = new Color(0.08f, 0.09f, 0.12f, 0.94f);

            // 标题 & 状态显示
            poolPlayer.titleText = CreateLabel(canvasGo.transform, "TitleText", "等待列表加载...", 28, new Vector2(0, 200), new Vector2(840, 44));
            poolPlayer.authorText = CreateLabel(canvasGo.transform, "AuthorText", "", 20, new Vector2(0, 155), new Vector2(840, 32));
            poolPlayer.metaText = CreateLabel(canvasGo.transform, "MetaText", "槽位 #0", 18, new Vector2(0, 120), new Vector2(840, 28));
            poolPlayer.statusText = CreateLabel(canvasGo.transform, "StatusText", "就绪", 18, new Vector2(0, -210), new Vector2(840, 30));

            // VRCUrlInputField (预填 ?code= 前缀)
            VRCUrlInputField urlInput = CreateUrlInput(canvasGo.transform, new Vector2(-110, 45), new Vector2(600, 52));
            urlInput.text = poolPlayer.privateListPrefix;
            poolPlayer.feedInput = urlInput;

            // 绑定按钮事件
            CreateUdonButton(canvasGo.transform, "BtnLoad", "加载 / 刷视频", new Vector2(280, 45), new Vector2(180, 52), poolPlayer, nameof(FeedPoolPlayer.OnFeedInputSubmit));
            CreateUdonButton(canvasGo.transform, "BtnPublic", "切回公共池", new Vector2(-330, -35), new Vector2(150, 46), poolPlayer, nameof(FeedPoolPlayer.ClearToPublicPool));
            CreateUdonButton(canvasGo.transform, "BtnAll", "全部", new Vector2(-165, -35), new Vector2(110, 46), poolPlayer, nameof(FeedPoolPlayer.SetPlatformAll));
            CreateUdonButton(canvasGo.transform, "BtnDouyin", "抖音", new Vector2(-45, -35), new Vector2(110, 46), poolPlayer, nameof(FeedPoolPlayer.SetPlatformDouyin));
            CreateUdonButton(canvasGo.transform, "BtnBili", "B站", new Vector2(75, -35), new Vector2(110, 46), poolPlayer, nameof(FeedPoolPlayer.SetPlatformBilibili));
            CreateUdonButton(canvasGo.transform, "BtnAcfun", "A站", new Vector2(195, -35), new Vector2(110, 46), poolPlayer, nameof(FeedPoolPlayer.SetPlatformAcfun));
            CreateUdonButton(canvasGo.transform, "BtnPrev", "上一条", new Vector2(-130, -120), new Vector2(200, 56), poolPlayer, nameof(FeedPoolPlayer.PlayPrev));
            CreateUdonButton(canvasGo.transform, "BtnNext", "下一条", new Vector2(130, -120), new Vector2(200, 56), poolPlayer, nameof(FeedPoolPlayer.PlayNext));

            Selection.activeGameObject = root;
            Debug.Log("[VRCFeedVideoPlayer] 已创建独立刷视频控制面板并预烘焙 10,000 个固定槽位。请在 Inspector 中绑定你的播放器。");
        }

        private static TMP_Text CreateLabel(Transform parent, string name, string text, float fontSize, Vector2 pos, Vector2 size)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            TextMeshProUGUI tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = Color.white;
            return tmp;
        }

        private static VRCUrlInputField CreateUrlInput(Transform parent, Vector2 pos, Vector2 size)
        {
            GameObject go = new GameObject("FeedUrlInput");
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            Image img = go.AddComponent<Image>();
            img.color = new Color(0.16f, 0.18f, 0.24f, 1f);

            GameObject textGo = new GameObject("Text");
            textGo.transform.SetParent(go.transform, false);
            RectTransform textRt = textGo.AddComponent<RectTransform>();
            textRt.anchorMin = Vector2.zero;
            textRt.anchorMax = Vector2.one;
            textRt.offsetMin = new Vector2(12, 4);
            textRt.offsetMax = new Vector2(-12, -4);
            Text txt = textGo.AddComponent<Text>();
            txt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            txt.fontSize = 20;
            txt.color = Color.white;
            txt.supportRichText = false;
            txt.alignment = TextAnchor.MiddleLeft;

            VRCUrlInputField input = go.AddComponent<VRCUrlInputField>();
            input.textComponent = txt;
            return input;
        }

        private static void CreateUdonButton(Transform parent, string name, string label, Vector2 pos, Vector2 size, UdonSharp.UdonSharpBehaviour target, string eventName)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            Image img = go.AddComponent<Image>();
            img.color = new Color(0.22f, 0.45f, 0.85f, 1f);

            Button btn = go.AddComponent<Button>();
            btn.targetGraphic = img;

            UdonBehaviour udon = UdonSharpEditor.UdonSharpEditorUtility.GetBackingUdonBehaviour(target);
            if (udon != null)
            {
                UnityAction<string> action = udon.SendCustomEvent;
                UnityEventTools.AddStringPersistentListener(btn.onClick, action, eventName);
            }

            CreateLabel(go.transform, "Label", label, 20, Vector2.zero, size);
        }
    }
}
