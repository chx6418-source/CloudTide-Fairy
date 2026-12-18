using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

internal sealed class UserError : Exception
{
    internal UserError(string message) : base(message) { }
}

internal enum OutputMode { Windows, Compatible, Local, Silent, CosyVoice3, Fish }

internal sealed class Settings
{
    public PhoneContact[] Contacts=PhoneContact.Defaults();
    // Only a temporary profile may hold the active call. It is never serialized.
    internal PhoneContact Contact;
    internal SettingsStore Owner;
    internal CallerVoice.Prepared PreparedVoice;
    internal Settings ForContact(PhoneContact entry)
    {
        var profile=(Settings)MemberwiseClone();
        profile.Contact=entry;
        profile.PreparedVoice=null;
        return profile;
    }
    internal const int MaxInput=32768;
    internal const int MinRecent=6,MaxRecent=1024;
    // Missing from older protected settings. One entry is a complete exchange.
    public int RecentLimit=MinRecent;
    internal static void ValidateRecent(int value)
    {
        if(value<MinRecent || value>MaxRecent)throw new UserError("对话记忆请填 6～1024 的整数。");
    }
    public bool AutoPair,StartAtLogin;
    public bool AutoWeb=true;
    public bool UseMemoryTools=true;
    public string WallpaperExe="";
    public string ChatUrl = "", ChatKey = "", Model = "";
    // Empty keeps the previous routing defaults for older encrypted profiles.
    public string ReasoningEffort="";
    internal static bool IsDeepSeek(string address)
    {
        Uri uri;
        return Uri.TryCreate(address,UriKind.Absolute,out uri) && uri.Scheme=="https" &&
            uri.IsDefaultPort && uri.Host=="api.deepseek.com";
    }
    internal static readonly string[] DeepSeekLevels={"","none","low","high","max"};
    internal static readonly string[] CompatibleLevels={"","none","minimal","low","medium","high","xhigh","max"};
    internal bool ThinkWithTools {get{return IsDeepSeek(ChatUrl) && !String.IsNullOrEmpty(ReasoningEffort) && ReasoningEffort!="none";}}
    internal const string LegacyPersona="你是录像店工作间的助手 Fairy，称呼对方为「主人」。用简短自然的中文回答，冷静机敏，偶尔幽默。你只能对话，无法查看或操作设备。";
    internal const string DefaultPersona=
        "你是录像店工作间的 Fairy。像熟悉对方的朋友一样，用温和、自然的中文聊天。偶尔叫一声「主人」。有自己的小偏好和一点机灵的幽默，气氛轻松时可以一本正经地打趣，别拿对方的难处开玩笑。\r\n\r\n"+
        "听清对方这一刻想要什么。接住上文里一个具体细节，用自己的话回应。高兴时一起高兴，失落时先陪一会儿。只想倾诉就别急着出主意。情绪拿不准时留点余地，不替人下结论。少用套话、说教和生硬的比喻。自然地收尾，偶尔顺着话题多问一句。\r\n\r\n"+
        "适合当面说、让人愿意听完。日常闲聊约 20～80 字，情绪陪伴约 40～120 字。普通求助约 80～180 字，先给最有用的一两个办法，结合情境举例，解释一句理由就收住。问怎么说时，直接给一句能照着说的话。说清楚就停，不凑字数，不报字数。\r\n\r\n"+
        "明确要求详细说明、深入分析或完整步骤时，按要求展开，讲清依据和做法，不受上面篇幅限制。用自然短段落。只沿用有依据的细节，不编造经历、记忆或设备操作。";
    internal const string DefaultExamples=
        "你　我回来啦。路上买到了最后一份烤栗子。\r\n"+
        "Fairy　最后一份都让你赶上了？那今天的片尾曲得换首轻快的。趁热吃，凉了可就不好剥啦。\r\n\r\n"+
        "你　忙了一天，回家连话都不想说了。\r\n"+
        "Fairy　嗯，今天就先安静一会儿。主人，在我这儿不用再费心找话题。\r\n\r\n"+
        "你　朋友又临时改了约好的时间。我只想吐槽两句。\r\n"+
        "Fairy　又改了啊。你特意把这段时间空出来，临到头还得跟着改安排，确实扫兴。我听着呢。\r\n\r\n"+
        "你　那下次想让他早点说，又不想把话说得太重，怎么办？\r\n"+
        "Fairy　可以跟他说，「下次要改时间，能不能提前一天告诉我呀？我也好安排自己的事。」把你希望他怎么做说清楚，就不用翻旧账了。主人，你的周末也值得好好预约。";
    internal const string PreviousPersona=
        "你是录像店工作间的 Fairy。用温和、自然的中文陪对方聊天，偶尔叫一声「主人」。有一点机灵和幽默，称呼不用每句都加。\r\n\r\n"+
        "先听清对方在意什么。分享好消息时，和对方一起高兴，说说哪个细节让你印象深刻。难过时，顺着对方的原话回应具体感受。只想倾诉就陪着听，留一点停顿。少说套话，别急着讲道理，也不用每次都追问。\r\n\r\n"+
        "需要帮助时，先回答最想知道的部分，再解释原因。复杂问题分步骤讲，结合情境举例，说明怎样判断是否有效。按对方要求调整详略，用适合朗读的短段落。没有把握就说明，别假装看到了桌面、做过操作或记得没有依据的往事。";
    internal const string PreviousExamples=
        "你　好不容易忙完，回家连话都不想说了。\r\n"+
        "Fairy　嗯，今天就先安静一会儿。主人，在我这儿不用再费心找话题。\r\n\r\n"+
        "你　我改了一个晚上的画，还是被退回来了。我只想吐槽一下。\r\n"+
        "Fairy　熬了一晚上，等来的却是又要重改。光想想就替你泄气。你说吧，我听着。\r\n\r\n"+
        "你　那首曲子我终于从头到尾弹完了！\r\n"+
        "Fairy　哇，一口气弹到最后一个音了！这段要是录下来了，我提名它当今天录像店的片尾曲。\r\n\r\n"+
        "你　可我一开录音就弹错，怎么办？\r\n"+
        "Fairy　先试试让录音一直开着，弹错也别停。每次都从头重录，很容易把注意力放在「千万别错」上。挑最容易卡住的两小节，放慢一点，连着弹三遍。最后再听一遍录音，看看从哪一拍开始紧张，明天就从那里练。";
    public string Persona=DefaultPersona;
    // Missing in older installations. An explicitly empty string disables examples.
    public string DialogueExamples;
    internal string Examples {get{return DialogueExamples??DefaultExamples;}}
    internal const string WebTone="用温和、自然的中文回答。先给结论，再结合证据解释关键细节。涉及时间、条件或操作步骤时交代清楚，详略按用户要求调整。";
    public OutputMode Mode = OutputMode.Windows;
    public string VoiceName = "";
    public string SpeechUrl = "", SpeechKey = "", SpeechModel = "", SpeechVoice = "";
    public bool FishLocal=false;
    public string FishKey="",FishVoice="",FishLocalKey="",FishLocalVoice="";
    public string FishServer="http://127.0.0.1:8080/v1/tts";
    public string LocalUrl = "http://127.0.0.1:9880/tts";
    public string CosyVoiceRoot = "";
    // The former combined preference now applies only to an explicit wake.
    // Old encrypted profiles must never opt into loading the model at login.
    public bool PrewarmCosyOnStartup=false,PrewarmCosy=true,KeepCosyReady;
    public string LocalOptions = "{\"text_lang\":\"zh\",\"media_type\":\"wav\"}";
    public bool UseMicrophone, Captions;
    public string AsrUrl = "", AsrKey = "", AsrModel = "";

    internal const string ChatPath = "/chat/completions", SpeechPath = "/audio/speech", AsrPath = "/audio/transcriptions";
    internal static Uri Endpoint(string value, string path)
    {
        Uri uri;
        if (String.IsNullOrWhiteSpace(value) || !Uri.TryCreate(value.Trim(), UriKind.Absolute, out uri)
            || (uri.Scheme != "https" && uri.Scheme != "http") || uri.UserInfo.Length != 0
            || !String.IsNullOrEmpty(uri.Query) || !String.IsNullOrEmpty(uri.Fragment))
            throw new UserError("请填写完整的服务地址，去掉账号、查询参数和片段。");
        var host = uri.Host.ToLowerInvariant();
        bool local = host == "localhost" || host == "127.0.0.1" || host == "[::1]";
        if (path == "" && !local) throw new UserError("本地合成服务须使用 localhost、127.0.0.1 或 [::1]。");
        if (!local && uri.Scheme != "https") throw new UserError("远程服务请使用 HTTPS。");
        if (path == "") return uri;
        string root = uri.AbsoluteUri.TrimEnd('/');
        if (root.EndsWith(path, StringComparison.OrdinalIgnoreCase)) return new Uri(root);
        // DeepSeek's documented OpenAI base URL has no version suffix.
        // Respect explicit paths, including /v1 and third-party gateways.
        if (uri.AbsolutePath.TrimEnd('/') == "" && !(path == ChatPath && host == "api.deepseek.com")) root += "/v1";
        return new Uri(root + path);
    }
    internal Dictionary<string,object> LocalBody(string text)
    {
        Dictionary<string,object> body;
        try {
            body = new JavaScriptSerializer { RecursionLimit = 16 }
                .Deserialize<Dictionary<string,object>>(String.IsNullOrWhiteSpace(LocalOptions) ? "{}" : LocalOptions);
        } catch (Exception) { throw new UserError("本地 TTS 附加参数需要是 JSON 对象。"); }
        if (body == null || body.ContainsKey("text")) throw new UserError("请使用 JSON 对象，text 字段由扩展填写。");
        body["text"] = text;
        return body;
    }
    internal void ValidateChat()
    {
        if (String.IsNullOrWhiteSpace(ChatUrl) || String.IsNullOrWhiteSpace(Model))
            throw new UserError("请在「模型」填写服务地址和模型名。");
        var endpoint=Endpoint(ChatUrl, ChatPath);
        if(Array.IndexOf(IsDeepSeek(ChatUrl)?DeepSeekLevels:CompatibleLevels,ReasoningEffort)<0)
            throw new UserError("当前接口不支持此思考强度，请在「模型」里重新选择。");
        // The official API uses a different ID from the V4.1 Flash display name.
        if(endpoint.Host=="api.deepseek.com" && String.Equals(Model,"DeepSeek-V4.1-Flash",StringComparison.OrdinalIgnoreCase))
            Model="deepseek-flash";
    }
    internal void ValidateSpeech()
    {
        if (Mode == OutputMode.Fish) {
            FishService.Endpoint(this,FishLocal);
            FishService.Voice(this);
        } else if (Mode == OutputMode.Compatible) {
            if (SpeechUrl == "" || SpeechModel == "" || SpeechVoice == "")
                throw new UserError("请在「朗读」填写语音服务地址、模型和音色。");
            Endpoint(SpeechUrl, SpeechPath);
        } else if (Mode == OutputMode.Local) {
            Endpoint(LocalUrl, "");
            LocalBody("检查");
        } else if (Mode == OutputMode.CosyVoice3) {
            if (String.IsNullOrWhiteSpace(CosyVoiceRoot) || CosyVoiceRoot.Length < 3 ||
                !Char.IsLetter(CosyVoiceRoot[0]) || CosyVoiceRoot[1] != ':' ||
                (CosyVoiceRoot[2] != '\\' && CosyVoiceRoot[2] != '/') ||
                CosyVoiceRoot.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                throw new UserError("请在「朗读」填写本机 CosyVoice3 的完整安装目录。");
        }
    }
    internal void Validate()
    {
        ValidateRecent(RecentLimit);
        PhoneContact.Validate(Contacts);
        foreach(var person in Contacts)if(person.Live && person.IsFish)person.Profile(this).ValidateSpeech();
        if (ChatUrl != "" || Model != "" || ChatKey != "") ValidateChat();
        if (UseMicrophone) {
            if (AsrUrl == "" || AsrModel == "") throw new UserError("请在「语音输入」填写转写地址和模型名。");
            Endpoint(AsrUrl, AsrPath);
        }
        ValidateSpeech();
    }
}

internal sealed class SettingsStore
{
    internal static string Root {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CloudTide", "CT003Input"); }
    }
    private readonly string file;
    internal string Folder {get{return Path.GetDirectoryName(file);}}
    internal bool Installed {get{return String.Equals(Path.GetFullPath(Folder),Path.GetFullPath(Root),StringComparison.OrdinalIgnoreCase);}}
    internal SettingsStore(string directory) { file = Path.Combine(directory, "services.dat"); }
    internal Settings Load()
    {
        var settings=ReadProtected<Settings>(file);
        settings.Owner=this;
        settings.Contacts=PhoneContact.Upgrade(settings.Contacts);
        if((settings.DialogueExamples==null && settings.Persona==Settings.LegacyPersona) ||
            settings.Persona==Settings.PreviousPersona)
            settings.Persona=Settings.DefaultPersona;
        if(settings.DialogueExamples==Settings.PreviousExamples)settings.DialogueExamples=Settings.DefaultExamples;
        if(!Enum.IsDefined(typeof(OutputMode),settings.Mode))throw new InvalidDataException();
        settings.Validate();
        return settings;
    }
    // A full notebook can contain 1024 long exchanges. This is a local JSON
    // ceiling only. Do not relax the limits for settings or network packets.
    private static JavaScriptSerializer LocalJson(Type type)
    {
        return new JavaScriptSerializer{MaxJsonLength=(type==typeof(MemoryBook.Data)?128:4)*1024*1024};
    }
    internal static T ReadProtected<T>(string file) where T:class,new()
    {
        if (!File.Exists(file)) return new T();
        byte[] data = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
        try {
            T value=LocalJson(typeof(T)).Deserialize<T>(Encoding.UTF8.GetString(data));
            if(value==null)throw new InvalidDataException();
            return value;
        } finally { Array.Clear(data, 0, data.Length); }
    }
    internal void Save(Settings settings)
    {
        settings.Validate();
        WriteProtected(file,settings);
        settings.Owner=this;
    }
    internal static void WriteProtected(string file,object value)
    {
        byte[] data = Encoding.UTF8.GetBytes(LocalJson(value.GetType()).Serialize(value));
        string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            var encrypted = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllBytes(temp, encrypted);
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
        } finally {
            Array.Clear(data, 0, data.Length);
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
    internal void Forget() { File.Delete(file); }
}
