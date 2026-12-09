using System;
using System.Collections.Generic;
namespace Dafeiyu
{
    public sealed class ServicePreset
    {
        public string Name,Url,Model,Protocol,Note;
        public string Id="",BrandId="",Group="api";
        public ServicePreset(string name,string url,string model,string protocol="openai",string note="")
        {Name=name;Url=url;Model=model;Protocol=protocol;Note=note;BrandId=ProviderIdentity.Brand(url);}
        public override string ToString(){return Name;}
    }
    public static class ServicePresets
    {
        static ServicePreset Preset(string id,string name,string brand,string url,string protocol="openai",string model="",string group="api",string note="")
        {return new ServicePreset(name,url,model,protocol,note){Id=id,BrandId=brand,Group=group};}
        public static IList<ServicePreset> For(string kind)
        {
            var items=new List<ServicePreset>{Preset("custom",TextResources.Get("servicePresets.for.listServicePresetServicePreset"),"custom","","auto")};
            if(kind=="live"){
                items.Add(Preset("gemini-live","Gemini Live","gemini","wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent","gemini-live","gemini-3.8-live"));
                items.Add(Preset("openai-live","OpenAI Realtime","openai","wss://api.openai.com/v1/realtime","openai-realtime","gpt-realtime"));
                items.Add(Preset("qwen-live",TextResources.Get("modelSettings.qwenRealtime"),"qwen","wss://dashscope.aliyuncs.com/api-ws/v1/realtime","qwen-realtime","qwen3-omni-flash-realtime"));
                items.Add(Preset("grok-live","Grok Voice","grok","wss://api.x.ai/v1/realtime","grok-realtime","grok-voice-latest"));
                items.Add(Preset("doubao-live",TextResources.Get("modelSettings.doubaoRealtime"),"doubao","wss://openspeech.bytedance.com/api/v3/realtime","doubao-realtime","1.3.0.0"));
                return items;
            }
            if(kind=="asr"||kind=="speech"){
                if(kind=="speech")items.Add(Preset("system",TextResources.CatalogFor("zh_CN").Get("modelSettings.systemVoice"),"system","","system-speech","system-default","local"));
                items.Add(Preset("deepseek", "DeepSeek", "deepseek", "https://api.deepseek.com/v1", ApiClient.DeepSeekAudioProtocol,
                    kind == "asr" ? ApiClient.DeepSeekAsrModel : ApiClient.DeepSeekSpeechModel));
                items.Add(Preset("mimo","MiMo","xiaomimimo","https://api.xiaomimimo.com/v1","mimo",kind=="asr"?"mimo-v2.5-asr":"mimo-v2.5-tts"));
                items.Add(Preset("mimo-token","Xiaomi Token Plan","xiaomimimo","https://token-plan-cn.xiaomimimo.com/v1","mimo",kind=="asr"?"mimo-v2.5-asr":"mimo-v2.5-tts"));
                items.Add(Preset("openai","OpenAI","openai","https://api.openai.com/v1","openai",kind=="asr"?"whisper-1":"tts-1"));
                return items;
            }
            items.Add(Preset("openai","OpenAI","openai","https://api.openai.com/v1"));
            items.Add(Preset("openai-compatible","OpenAI Compatible","openai",""));
            items.Add(Preset("openai-responses","OpenAI Responses","openai","https://api.openai.com/v1","responses"));
            items.Add(Preset("gemini-compatible","Gemini Compatible","gemini","https://generativelanguage.googleapis.com/v1beta","gemini"));
            items.Add(Preset("anthropic-compatible","Anthropic Compatible","anthropic","https://api.anthropic.com/v1","anthropic"));
            items.Add(Preset("deepseek","DeepSeek","deepseek","https://api.deepseek.com"));
            items.Add(Preset("deepseek-responses","DeepSeek Responses","deepseek","https://api.deepseek.com","responses"));
            items.Add(Preset("kimi","Kimi","moonshot","https://api.moonshot.cn/v1"));
            items.Add(Preset("kimi-coding","Kimi Coding Plan","moonshot","https://api.kimi.com/coding/v1"));
            items.Add(Preset("minimax","MiniMax","minimax","https://api.minimax.io/v1"));
            items.Add(Preset("minimax-token","MiniMax Token Plan","minimax","https://api.minimax.io/v1"));
            items.Add(Preset("zhipu",TextResources.CatalogFor("zh_CN").Get("providers.brands.zhipu"),"zhipu","https://open.bigmodel.cn/api/paas/v4"));
            items.Add(Preset("mimo","MiMo","xiaomimimo","https://api.xiaomimimo.com/v1"));
            items.Add(Preset("mimo-token","Xiaomi Token Plan","xiaomimimo","https://token-plan-cn.xiaomimimo.com/v1"));
            items.Add(Preset("xai","xAI","xai","https://api.x.ai/v1"));
            items.Add(Preset("longcat","LongCat","longcat","https://api.longcat.chat/openai/v1"));
            items.Add(Preset("openrouter","OpenRouter","openrouter","https://openrouter.ai/api/v1"));
            items.Add(Preset("nvidia","NVIDIA","nvidia","https://integrate.api.nvidia.com/v1"));
            items.Add(Preset("azure","Azure OpenAI","azure","","responses",note:"https://YOUR-RESOURCE.openai.azure.com/openai/v1"));
            items.Add(Preset("gemini-openai","Gemini OpenAI API","gemini","https://generativelanguage.googleapis.com/v1beta/openai"));
            items.Add(Preset("groq","Groq","groq","https://api.groq.com/openai/v1"));
            items.Add(Preset("302ai","302.AI","ai302","https://api.302.ai/v1"));
            items.Add(Preset("siliconflow","SiliconFlow","siliconflow","https://api.siliconflow.cn/v1"));
            items.Add(Preset("ppio","PPIO","ppio","https://api.ppio.com/openai"));
            items.Add(Preset("tokenpony","TokenPony","tokenpony","https://api.tokenpony.cn/v1"));
            items.Add(Preset("compshare","Compshare","compshare","https://api.modelverse.cn/v1"));
            items.Add(Preset("modelscope","ModelScope","modelscope","https://api-inference.modelscope.cn/v1"));
            items.Add(Preset("fastgpt","FastGPT","fastgpt","",note:"https://YOUR-FASTGPT-HOST/api/v2"));
            items.Add(Preset("doubao",TextResources.CatalogFor("zh_CN").Get("providers.brands.doubao"),"doubao","https://ark.cn-beijing.volces.com/api/v3"));
            items.Add(Preset("qwen",TextResources.CatalogFor("zh_CN").Get("providers.brands.qwen"),"qwen","https://dashscope.aliyuncs.com/compatible-mode/v1"));
            items.Add(Preset("ollama","Ollama","ollama","http://localhost:11434/v1",group:"local"));
            items.Add(Preset("lmstudio","LM Studio","lmstudio","http://localhost:1234/v1",group:"local"));
            return items;
        }
        public static IList<ServicePreset> Subscriptions()
        {
            return new List<ServicePreset>{
                Preset("codex","Codex","codex","https://api.openai.com/v1","codex-oauth",group:"subscription"),
                Preset("copilot","GitHub Copilot","copilot","","copilot-cli",group:"subscription"),
                Preset("deepseek-harness","DeepSeek Harness","deepseek","",DeepSeekHarnessAuth.Protocol,group:"subscription"),
                Preset("antigravity","Google Antigravity","antigravity","","antigravity-cli",group:"subscription"),
                Preset("xai-device","xAI","xai",XaiDeviceOAuth.Resource,XaiDeviceOAuth.Protocol,group:"subscription"),
                Preset("grok","Grok Build","grok","","grok-cli",group:"subscription")
            };
        }
        public static bool SameOrigin(string before,string after)
        {Uri a,b;return Uri.TryCreate(before,UriKind.Absolute,out a)&&Uri.TryCreate(after,UriKind.Absolute,out b)&&a.Scheme==b.Scheme&&String.Equals(a.Host,b.Host,StringComparison.OrdinalIgnoreCase)&&a.Port==b.Port;}
    }
}
