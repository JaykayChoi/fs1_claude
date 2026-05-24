using System.Collections.Generic;
using System.Linq;
using FS1.Core.Base;

namespace FS1.ViewModels.Chat
{
    /// <summary>
    /// Presentation state for the chat popup. Owns channel selection,
    /// whisper partner tracking, and hardcoded temp data that mirrors
    /// reference/claude_design/chat.html exactly.
    /// </summary>
    public sealed class ChatPopupViewModel
    {
        public ReactiveProperty<string> ActiveChannel { get; } = new("world");
        public ReactiveProperty<string> ActiveWhisperPartner { get; } = new(null);
        public ReactiveProperty<bool> IsPopupOpen { get; } = new(false);

        /// <summary>
        /// True when the whisper channel is active but no partner is selected yet
        /// (i.e. the UI should show the "add partner" input mode).
        /// </summary>
        public bool IsAddMode => ActiveChannel.Value == "whisper" && ActiveWhisperPartner.Value == null;

        // TODO(localization): replace all Korean constants with LocalizedString / CMS entries
        public const string ChannelWorldName = "월드";
        public const string ChannelSystemName = "시스템";
        public const string ChannelWhisperName = "귓속말";
        public const string SettingsLabel = "옵션";
        public const string BrandLabel = "CHANNELS";
        public const string SendLabel = "전송";
        public const string AddLabel = "추가";
        public const string InputPlaceholder = "대화 내용을 입력해 주세요…";
        public const string AddPartnerPlaceholder = "귓속말할 상대의 닉네임을 입력하세요…";
        public const string AddPartnerHint = "▸ 귓속말 상대 닉네임을 입력하고 » 추가 버튼을 눌러주세요";
        public const string PartnerListLabel = "귓속말 상대";
        public const string LastMsgNick = "루카스";
        public const string LastMsgText = "럼 증류소 3렙 찍었다 — 카리브 럼 레시피 풀리니까 진짜 좋네";
        public const string SettingsHeading = "채팅 옵션";
        public const string SettingsGroup1Label = "채널 표시";
        public const string SettingsGroup2Label = "알림 / 효과";
        public const string SettingsConfirmLabel = "확인";
        public const string ToggleWorldChat = "월드 채팅 표시";
        public const string ToggleSystemAlert = "시스템 알림 표시";
        public const string ToggleWhisperReceive = "귓속말 수신";
        public const string ToggleGuildChat = "길드 채팅 표시";
        public const string ToggleNewMsgSound = "새 메시지 사운드";
        public const string ToggleLoginNotify = "접속 알림 미니바 표시";
        public const string ToggleProfanityFilter = "비속어 필터";

        private readonly HashSet<string> openPartners = new();

        public List<ChatMessage> WorldMessages { get; }
        public List<ChatMessage> SystemMessages { get; }
        public List<WhisperPartner> WhisperPartners { get; }
        public Dictionary<string, List<ChatMessage>> WhisperConversations { get; }

        public IReadOnlyCollection<string> OpenPartners => openPartners;

        public ChatPopupViewModel()
        {
            WorldMessages = BuildWorldMessages();
            SystemMessages = BuildSystemMessages();
            WhisperPartners = BuildWhisperPartners();
            WhisperConversations = BuildWhisperConversations();
        }

        public void SwitchChannel(string channel)
        {
            ActiveChannel.Value = channel;
            ActiveWhisperPartner.Value = null;
        }

        public void OpenWhisper(string partnerKey)
        {
            openPartners.Add(partnerKey);
            ActiveWhisperPartner.Value = partnerKey;
        }

        public void CloseWhisper(string partnerKey)
        {
            openPartners.Remove(partnerKey);
            if (ActiveWhisperPartner.Value == partnerKey)
            {
                ActiveWhisperPartner.Value = null;
            }
        }

        private const int MaxPartnerNameLength = 20;

        public void AddWhisperPartner(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            name = name.Trim();
            if (name.Length > MaxPartnerNameLength)
            {
                name = name.Substring(0, MaxPartnerNameLength);
            }

            WhisperPartner existing = WhisperPartners.FirstOrDefault(p => p.Name == name);
            if (existing != null)
            {
                OpenWhisper(existing.Key);
                return;
            }

            string key = "p_" + WhisperPartners.Count;
            string[] avatars = { "🧝", "🤜", "🤵", "👷", "👰", "🤖", "🤫", "💃", "🧙", "🧞" };
            string icon = avatars[WhisperPartners.Count % avatars.Length];

            var partner = new WhisperPartner(key, name, icon, "", 0, "");
            WhisperPartners.Add(partner);
            WhisperConversations[key] = new List<ChatMessage>();
            OpenWhisper(key);
        }

        // ── Temp data builders matching reference HTML exactly ──

        private static List<ChatMessage> BuildWorldMessages()
        {
            // TODO(localization): all message text is temp Korean data
            return new List<ChatMessage>
            {
                new("🧑‍🌾", "sea", "마리아", "LV.42", false, "21:08",
                    "아 누구 사탕수수 남는 사람 있음? 럼 만들어야 되는데 3개 모자라요",
                    new[] { new RichSpan("사탕수수", "item") }),
                new("👨‍🍳", "leaf", "페드로", "VIP·3", true, "21:09",
                    "@마리아 나 한 12개 남아요 길드 창고에 넣어둘게", null),
                new("👒", "rose", "루시아", "LV.51", false, "21:10",
                    "오늘 럭키 룰렛에서 [전설] 코코넛 풍요의 인장 떴다 ㅋㅋㅋ 운 좋은 날",
                    new[]
                    {
                        new RichSpan("럭키 룰렛", "highlight"),
                        new RichSpan("[전설] 코코넛 풍요의 인장", "rare"),
                    }),
                new("🧔", "gold", "토마스", "LV.38", false, "21:11",
                    "축하 ㅎㅎ 부럽다... 나도 코코넛 와인 만들고 싶은데 인장 없어서 효율이 영", null),
                new("👩‍🔬", "purp", "엘레나", "VIP·5", true, "21:12",
                    "길드 주간 미션 누구 빠진 사람 있음? 오늘 21시 마감이라 빨리 와줘요 🙏", null),
                new("🧑‍🌾", "sea", "마리아", "LV.42", false, "21:14",
                    "페드로 고마워!! 받았어요 🍬", null),
                new("🧑‍🎓", "gold", "루카스", "LV.47", false, "21:16",
                    "럼 증류소 3렙 찍었다 — 카리브 럼 레시피 풀리니까 진짜 좋네",
                    new[] { new RichSpan("3렙", "highlight") }),
            };
        }

        private static List<ChatMessage> BuildSystemMessages()
        {
            // TODO(localization): all message text is temp Korean data
            return new List<ChatMessage>
            {
                new("📣", "sys", "시스템 공지", null, false, "19:00",
                    "시즌 4 「수확의 등불」이 개막되었습니다. 보상은 우편함에서 확인하세요.", null),
                new("🎉", "sys", "서버 알림", null, false, "20:14",
                    "전투력 TOP 9 「1st·별」 님이 서버에 접속하셨습니다.", null),
                new("🏆", "sys", "왕좌 쟁탈전", null, false, "20:57",
                    "「성역기사단장」 님이 이번 시즌 1위를 차지하였습니다. 2위: 「1st·영원」, 3위: 「문명기사단장」.", null),
                new("📦", "sys", "우편함", null, false, "21:00",
                    "일일 출석 보상이 도착했습니다. — 골드 × 2,400, 사료 × 5", null),
                new("⚙️", "sys", "점검 안내", null, false, "21:05",
                    "내일 새벽 03:00 ~ 05:00 정기 점검이 진행됩니다. 점검 중에는 게임 접속이 제한됩니다.", null),
            };
        }

        private static List<WhisperPartner> BuildWhisperPartners()
        {
            // TODO(localization): partner data is temp
            return new List<WhisperPartner>
            {
                new("pedro", "페드로", "👨‍🍳", "길드 창고에 사탕수수 12개 넣어뒀어요, 가져가요", 2, "21:09"),
                new("elena", "엘레나", "👩‍🔬", "주간 미션 한 자리 비어요. 같이 갈래요?", 1, "21:13"),
                new("lucia", "루시아", "👒", "아까 룰렛에서 뜬 인장 거래 가능하면 알려줘 ㅎㅎ", 4, "21:18"),
                new("thomas", "토마스", "🧔", "오키 내일 보자", 0, "어제"),
            };
        }

        private static Dictionary<string, List<ChatMessage>> BuildWhisperConversations()
        {
            // TODO(localization): conversation data is temp
            return new Dictionary<string, List<ChatMessage>>
            {
                ["pedro"] = new List<ChatMessage>
                {
                    new("👨‍🍳", "leaf", "페드로", null, false, "21:07",
                        "아까 월드에서 했던 그 사탕수수 알죠?", null),
                    new("🧑‍🌾", "sea", "나", null, false, "21:08",
                        "이 아직 3개 모자라요 ㅋㅋ", null),
                    new("👨‍🍳", "leaf", "페드로", null, false, "21:09",
                        "길드 창고에 사탕수수 12개 넣어뒀어요, 가져가요", null),
                    new("🧑‍🌾", "sea", "나", null, false, "21:10",
                        "고마워요!! 내일 코코넛 와인 만들어지면 드릴게요 🍷", null),
                },
                ["elena"] = new List<ChatMessage>
                {
                    new("👩‍🔬", "purp", "엘레나", null, false, "21:12",
                        "안녕하세요, 길드 주간 미션 아직 안 끝난 거 맞죠?", null),
                    new("👩‍🔬", "purp", "엘레나", null, false, "21:13",
                        "주간 미션 한 자리 비어요. 같이 갈래요? 보상이 [에픽] 마리아의 비밀 레시피",
                        new[] { new RichSpan("[에픽] 마리아의 비밀 레시피", "rare") }),
                },
                ["lucia"] = new List<ChatMessage>
                {
                    new("👒", "rose", "루시아", null, false, "21:15",
                        "아까 그 룰렛에서 뜬 거 봤죠?", null),
                    new("👒", "rose", "루시아", null, false, "21:18",
                        "아까 룰렛에서 뜬 [전설] 인장 거래 가능하면 알려줘 ㅎㅎ",
                        new[] { new RichSpan("[전설] 인장", "rare") }),
                },
                ["thomas"] = new List<ChatMessage>
                {
                    new("🧔", "gold", "토마스", null, false, "어제 22:40",
                        "형 오키 내일 활성화 생기면 같이 해요", null),
                    new("🧑‍🌾", "sea", "나", null, false, "어제 22:42",
                        "오키 내일 보자", null),
                },
            };
        }
    }


    /// <summary>
    /// One chat message — used for world, system, and whisper channels.
    /// </summary>
    public sealed class ChatMessage
    {
        public string AvatarEmoji { get; }
        public string AvatarStyle { get; }
        public string Nick { get; }
        public string Tier { get; }
        public bool IsVip { get; }
        public string Time { get; }
        public string Text { get; }
        public RichSpan[] RichSpans { get; }

        public ChatMessage(
            string avatarEmoji,
            string avatarStyle,
            string nick,
            string tier,
            bool isVip,
            string time,
            string text,
            RichSpan[] richSpans)
        {
            AvatarEmoji = avatarEmoji;
            AvatarStyle = avatarStyle;
            Nick = nick;
            Tier = tier;
            IsVip = isVip;
            Time = time;
            Text = text;
            RichSpans = richSpans;
        }
    }


    /// <summary>
    /// Inline rich-text span within a message (e.g. item name, highlight).
    /// </summary>
    public sealed class RichSpan
    {
        public string Text { get; }
        public string Style { get; }

        public RichSpan(string text, string style)
        {
            Text = text;
            Style = style;
        }
    }


    /// <summary>
    /// A whisper conversation partner shown in the partner list.
    /// </summary>
    public sealed class WhisperPartner
    {
        public string Key { get; }
        public string Name { get; }
        public string Icon { get; }
        public string LastMessage { get; }
        public int UnreadCount { get; }
        public string LastTime { get; }

        public WhisperPartner(
            string key,
            string name,
            string icon,
            string lastMessage,
            int unreadCount,
            string lastTime)
        {
            Key = key;
            Name = name;
            Icon = icon;
            LastMessage = lastMessage;
            UnreadCount = unreadCount;
            LastTime = lastTime;
        }
    }
}
