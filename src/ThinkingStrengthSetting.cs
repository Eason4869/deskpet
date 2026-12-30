using System;
using System.Collections.Generic;
using System.Linq;

namespace Dafeiyu
{
    internal static class ThinkingStrengthSetting
    {
        internal const string None="none",Low="low",Medium="medium",High="high",Ultra="ultra";
        internal static readonly string[] All={None,Low,Medium,High,Ultra};
        internal const string DefaultOptions="low,medium,high";

        internal static string[] Parse(string options)
        {
            var set=new HashSet<string>(StringComparer.Ordinal);
            foreach(string part in (options??"").Split(new[]{',',';',' '},StringSplitOptions.RemoveEmptyEntries))
            {
                string value=part.Trim().ToLowerInvariant();
                if(All.Contains(value))set.Add(value);
            }
            return All.Where(set.Contains).ToArray();
        }

        internal static string[] Values(string options)
        {
            string[] selected=Parse(options);
            return selected.Length==0?Parse(DefaultOptions):selected;
        }

        internal static string NormalizeOptions(string options)
        {
            return String.Join(",",Values(options));
        }

        internal static string FromLevels(int levels)
        {
            switch(levels<3?3:levels>5?5:levels)
            {
                case 3: return DefaultOptions;
                case 4: return "none,low,high,ultra";
                default: return String.Join(",",All);
            }
        }

        internal static string Toggle(string options,string value)
        {
            var selected=Values(options).ToList();
            if(!All.Contains(value))return String.Join(",",selected);
            if(selected.Contains(value))selected.Remove(value);else selected.Add(value);
            if(selected.Count==0)selected=Values(options).ToList();
            return String.Join(",",All.Where(selected.Contains));
        }

        internal static int Count(string options)
        {
            return Values(options).Length;
        }

        internal static string Normalize(string value,string options)
        {
            string normalized=(value??"").Trim().ToLowerInvariant();
            string[] values=Values(options);
            if(values.Contains(normalized))return normalized;
            int target=Array.IndexOf(All,normalized);
            if(target<0)target=Array.IndexOf(All,Medium);
            string best=values[0];int distance=Int32.MaxValue;
            foreach(string candidate in values)
            {
                int current=Math.Abs(Array.IndexOf(All,candidate)-target);
                if(current<distance){best=candidate;distance=current;}
            }
            return best;
        }

        internal static int Index(string value,string options)
        {
            return Math.Max(0,Array.IndexOf(Values(options),Normalize(value,options)));
        }

        internal static string FromIndex(int index,string options)
        {
            string[] values=Values(options);
            return values[Math.Max(0,Math.Min(values.Length-1,index))];
        }

        internal static string Label(string value)
        {
            switch((value??"").Trim().ToLowerInvariant())
            {
                case None: return TextResources.Get("thinkingStrength.none");
                case Low: return TextResources.Get("thinkingStrength.low");
                case High: return TextResources.Get("thinkingStrength.high");
                case Ultra: return TextResources.Get("thinkingStrength.ultra");
                default: return TextResources.Get("thinkingStrength.medium");
            }
        }

        // Every model can pick a thinking strength; each protocol maps it to its own parameter.
        internal static bool Supports(ConnectionSettings settings)
        {
            return settings!=null;
        }

        internal static string RequestValue(ConnectionSettings settings)
        {
            string value=(settings==null?"":settings.ThinkingStrength??"").Trim().ToLowerInvariant();
            return All.Contains(value)?value:Medium;
        }

        internal static string MatchOption(IEnumerable<string> values,string strength)
        {
            string canonical=Normalize(strength,String.Join(",",All));
            string[] aliases=canonical==None?new[]{"none","off","disabled"}:canonical==Low?new[]{"low","light","minimal"}:canonical==Medium?new[]{"medium","mid","normal"}:canonical==High?new[]{"high"}:new[]{"ultra","max","xhigh","highest"};
            var available=values.Where(value=>!String.IsNullOrWhiteSpace(value)).ToList();
            foreach(string alias in aliases)
            {
                string found=available.FirstOrDefault(value=>String.Equals(value.Trim(),alias,StringComparison.OrdinalIgnoreCase));
                if(found!=null)return found.Trim();
            }
            return "";
        }

        // Codex app-server turn/start accepts its own effort names.
        internal static string CodexEffort(string strength)
        {
            switch(Normalize(strength,String.Join(",",All)))
            {
                case None: return "minimal";
                case Low: return "low";
                case High: return "high";
                case Ultra: return "xhigh";
                default: return "medium";
            }
        }

        static bool IsMiMo(ConnectionSettings settings)
        {
            return ApiClient.IsMiMo(settings) || (settings.Model??"").Trim().StartsWith("mimo-",StringComparison.OrdinalIgnoreCase) || ProviderIdentity.Brand(settings.BaseUrl)=="xiaomimimo";
        }

        static bool IsDeepSeek(ConnectionSettings settings)
        {
            return ProviderIdentity.Brand(settings.BaseUrl)=="deepseek" || settings.Protocol==DeepSeekHarnessAuth.Protocol || (settings.Model??"").Trim().StartsWith("deepseek",StringComparison.OrdinalIgnoreCase);
        }

        static bool IsXai(ConnectionSettings settings)
        {
            return settings.Protocol==XaiDeviceOAuth.Protocol || ProviderIdentity.Brand(settings.BaseUrl)=="xai";
        }

        static bool IsOpenAi(ConnectionSettings settings)
        {
            return ProviderIdentity.Brand(settings.BaseUrl)=="openai" || settings.Protocol=="responses";
        }

        static string DeepSeekEffort(string value)
        {
            switch(value)
            {
                case Low: return "low";
                case Ultra: return "max";
                default: return "high";
            }
        }

        static string Effort(ConnectionSettings settings,string value,bool responses)
        {
            if(IsDeepSeek(settings))return value==None?"none":DeepSeekEffort(value);
            if(IsMiMo(settings))return value==None?"none":value==Ultra?High:value;
            if(IsXai(settings))return value==None?"none":value==Ultra?High:value;
            switch(value)
            {
                case None: return "none";
                case Low: return "low";
                case High: return "high";
                case Ultra: return IsOpenAi(settings)?"xhigh":"high";
                default: return "medium";
            }
        }

        // OpenAI-compatible Chat Completions. MiMo and DeepSeek use the documented
        // thinking toggle; DeepSeek additionally accepts reasoning_effort low/medium/high/max.
        internal static void ApplyChatCompletions(ConnectionSettings settings,IDictionary<string,object> body)
        {
            if(settings==null || body==null)return;
            string value=RequestValue(settings);
            if(IsMiMo(settings))
            {
                body["thinking"]=new Dictionary<string,object>{{"type",value==None?"disabled":"enabled"}};
                return;
            }
            if(IsDeepSeek(settings))
            {
                body["thinking"]=new Dictionary<string,object>{{"type",value==None?"disabled":"enabled"}};
                if(value!=None)body["reasoning_effort"]=DeepSeekEffort(value);
                return;
            }
            body["reasoning_effort"]=Effort(settings,value,false);
        }

        // Anthropic Messages protocol. DeepSeek Harness/MiMo compatible endpoints use
        // the documented thinking toggle; Anthropic uses budget_tokens.
        internal static void ApplyAnthropic(ConnectionSettings settings,IDictionary<string,object> body)
        {
            if(settings==null || body==null)return;
            string value=RequestValue(settings);
            if(IsMiMo(settings) || IsDeepSeek(settings))
            {
                body["thinking"]=new Dictionary<string,object>{{"type",value==None?"disabled":"enabled"}};
                if(value!=None && IsDeepSeek(settings) && !IsMiMo(settings))
                    body["output_config"]=new Dictionary<string,object>{{"effort",DeepSeekEffort(value)}};
                return;
            }
            if(value==None)
            {
                body["thinking"]=new Dictionary<string,object>{{"type","disabled"}};
                return;
            }
            int budget=value==Low?1024:value==Medium?4096:value==High?8192:16384;
            int maxTokens;
            if(TryMaxTokens(body,out maxTokens))
            {
                if(maxTokens<=1024)return;
                budget=Math.Min(budget,maxTokens-1);
                if(budget<1024)budget=1024;
            }
            body["thinking"]=new Dictionary<string,object>{{"type","enabled"},{"budget_tokens",budget}};
        }

        internal static void ApplyResponses(ConnectionSettings settings,IDictionary<string,object> body)
        {
            if(settings==null || body==null)return;
            body["reasoning"]=new Dictionary<string,object>{{"effort",Effort(settings,RequestValue(settings),true)}};
        }

        // Gemini generateContent: Gemini 3+ uses thinkingLevel, Gemini 2.5 uses thinkingBudget.
        internal static void ApplyGemini(ConnectionSettings settings,IDictionary<string,object> payload)
        {
            if(settings==null || payload==null)return;
            string model=(settings.Model??"").Trim();
            if(model.StartsWith("models/",StringComparison.Ordinal))model=model.Substring(7);
            if(model.Length==0)return;
            string lower=model.ToLowerInvariant(),value=RequestValue(settings);
            var config=new Dictionary<string,object>();
            bool modern=lower.StartsWith("gemini-3") || lower.StartsWith("gemini-4") || lower.StartsWith("gemini-helium") || lower.StartsWith("gemini-carbon") || lower.StartsWith("gemini-hydrogen") || lower.StartsWith("gemini-neon");
            if(modern)
            {
                string level=value==None?"minimal":value==Low?"low":value==Medium?"medium":value==High?"high":"xhigh";
                bool pro3=lower.StartsWith("gemini-3") && lower.Contains("pro");
                if(pro3){if(level=="minimal")level="low";else if(level=="medium"||level=="xhigh")level="high";}
                if(level=="minimal" && lower.Contains("3.8-flash"))level="low";
                if(level=="xhigh" && !(lower.StartsWith("gemini-4")||lower.StartsWith("gemini-helium")||lower.StartsWith("gemini-hydrogen")||lower.StartsWith("gemini-neon")))level="high";
                config["thinkingLevel"]=level;config["includeThoughts"]=true;
            }
            else if(lower.StartsWith("gemini-2.5"))
            {
                int budget=value==None?0:value==Low?1024:value==Medium?4096:value==High?8192:16384;
                if(value==None && lower.Contains("pro"))budget=128;
                config["thinkingBudget"]=budget;config["includeThoughts"]=true;
            }
            else return;
            payload["generationConfig"]=new Dictionary<string,object>{{"thinkingConfig",config}};
        }

        static bool TryMaxTokens(IDictionary<string,object> body,out int maxTokens)
        {
            maxTokens=0;object raw;
            if(body==null || !body.TryGetValue("max_tokens",out raw) || raw==null)return false;
            try{maxTokens=Convert.ToInt32(raw);return maxTokens>0;}
            catch(Exception){return false;}
        }
    }
}
