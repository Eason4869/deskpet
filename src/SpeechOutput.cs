using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Speech.Synthesis;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;
namespace Dafeiyu
{
    public sealed class SpeechOutput : IReplySpeech
    {
        private readonly ApiClient api;
        private readonly string cacheDirectory;
        private readonly Dispatcher dispatcher;
        private SpeechSynthesizer activeVoice;
        private MediaPlayer activePlayer;
        private double activeWaveGain=1.0;
        private CancellationTokenSource active;
        private volatile int currentVolume=50;
        private bool disposed;
        public SpeechOutput(ApiClient client,string directory,Dispatcher uiDispatcher){api=client;cacheDirectory=directory;dispatcher=uiDispatcher;}
        public void SetVolume(int volume)
        {
            currentVolume=Math.Max(0,Math.Min(100,volume));
            if(!dispatcher.CheckAccess()){if(!dispatcher.HasShutdownStarted)dispatcher.BeginInvoke(new Action(delegate{SetVolume(currentVolume);}));return;}
            if(activeVoice!=null)activeVoice.Volume=NativeVoiceVolume();
            if(activePlayer!=null)activePlayer.Volume=MediaVolume(PlaybackGain.Linear(currentVolume),activeWaveGain);
        }
        public Task SpeakAsync(string reply,PetSettings settings,CancellationToken cancel)
        {
            var language=LanguageRequestScope.Capture();
            if(!dispatcher.CheckAccess() || !(SynchronizationContext.Current is DispatcherSynchronizationContext))
                return dispatcher.InvokeAsync(new Func<Task>(delegate {return SpeakOnUiAsync(reply,settings,cancel,language);}),DispatcherPriority.Normal,cancel).Task.Unwrap();
            return SpeakOnUiAsync(reply,settings,cancel,language);
        }
        private async Task SpeakOnUiAsync(string reply,PetSettings settings,CancellationToken cancel,LanguageSelection language)
        {
            cancel.ThrowIfCancellationRequested();
            if(disposed)throw new ObjectDisposedException("SpeechOutput");if(active!=null)throw new InvalidOperationException(TextResources.Get("speechOutput.speakOnUiAsync.text"));
            currentVolume=Math.Max(0,Math.Min(100,settings.Volume));
            string text=Regex.Replace(reply??"","```[\\s\\S]*?```",TextResources.Get("speech.codeOmitted",language));text=Regex.Replace(text,"[\\*#`]|https?://\\S+","").Trim();
            if(text.Length>1800)text=TextResources.FormatForLanguage(language,"speechOutput.speakOnUiAsync.textTextSubstring",text.Substring(0,1800));if(text.Length==0 || settings.Volume==0)return;
            using(var reading=CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                active=reading;reading.CancelAfter(TimeSpan.FromMinutes(4));
                try
                {
                    if(settings.UseCloudVoice)
                    {
                        var connection=settings.SpeechConnection();
                        var voice=settings.ModelVoice("speech");
                        await SpeakBuffered(text,(part,token)=>api.SpeechAsync(connection,voice,part,token),reading.Token,language);
                    }
                    else await SpeakSystem(text,reading.Token,language,ConfiguredSystemVoice(settings));
                }
                finally {if(Object.ReferenceEquals(active,reading))active=null;}
            }
        }
        private async Task<bool> SpeakBuffered(string text,Func<string,CancellationToken,Task<byte[]>> synthesize,CancellationToken token,LanguageSelection language)
        {
            using(var parts=SpeechParts(text).GetEnumerator())
            using(var pending=CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                Task<byte[]> next=null;
                bool played=false;
                ExceptionDispatchInfo failure=null;
                try
                {
                    if(parts.MoveNext())next=synthesize(parts.Current,pending.Token);
                    while(next!=null)
                    {
                        var current=next;
                        next=null;
                        var wave=await current;
                        token.ThrowIfCancellationRequested();
                        if(wave==null)
                        {
                            if(played)throw SystemVoiceUnavailable(language);
                            return false;
                        }

                        var playback=PlayWave(wave,currentVolume,token);
                        // Keep one segment ready without making the first wait for the rest.
                        if(parts.MoveNext())next=synthesize(parts.Current,pending.Token);
                        await playback;
                        played=true;
                    }
                }
                catch(Exception error)
                {
                    if(next!=null)
                    {
                        pending.Cancel();
                        failure=ExceptionDispatchInfo.Capture(error);
                    }
                    else throw;
                }
                if(failure!=null)
                {
                    // Playback owns the outcome when it fails or is stopped.
                    try{await next;}catch(Exception){}
                    failure.Throw();
                }
                return played;
            }
        }
        private static IEnumerable<string> SpeechParts(string text)
        {
            for(int start=0;start<text.Length;)
            {
                int limit=Math.Min(text.Length,start+(start==0?120:300));
                int end=limit;
                if(limit<text.Length)
                {
                    int pause=0;
                    for(int index=limit-1;index>=start+(limit-start)/2;index--)
                    {
                        char value=text[index];
                        if("\n。！？!?".IndexOf(value)>=0 || (value=='.'&&char.IsWhiteSpace(text[index+1])))
                        {
                            end=index+1;
                            break;
                        }
                        if(pause==0 && (char.IsWhiteSpace(value)||"；;，,、：:".IndexOf(value)>=0))pause=index+1;
                    }
                    if(end==limit && pause!=0)end=pause;
                    if(char.IsHighSurrogate(text[end-1])&&char.IsLowSurrogate(text[end]))end--;
                }
                string part=text.Substring(start,end-start).Trim();
                if(part.Length>0)yield return part;
                start=end;
            }
        }
        private void CancelOnUi(CancellationToken token,TaskCompletionSource<bool> completion,Action stop)
        {
            completion.TrySetCanceled();
            if(!dispatcher.HasShutdownStarted)dispatcher.BeginInvoke(new Action(delegate {if(token.IsCancellationRequested)stop();}));
        }
        internal static string ConfiguredSystemVoice(PetSettings settings)
        {
            ServiceProviderSettings group;
            if(settings.Speech.Protocol!="system-speech" || !settings.AudioProviders.TryGetValue("speech",out group))return "";
            var provider=group.Providers.Find(p=>p.Id==group.ActiveProviderId);string name;
            return provider!=null && provider.ModelVoices.TryGetValue(settings.Speech.Model,out name)?name:"";
        }
        private async Task SpeakSystem(string text,CancellationToken token,LanguageSelection language,string requestedVoice)
        {
            token.ThrowIfCancellationRequested();
            bool automatic=String.IsNullOrWhiteSpace(requestedVoice),hasLanguageVoice;
            using(var voice=OpenSystemVoice(language,requestedVoice,automatic,out hasLanguageVoice))
            {
                if(automatic&&!hasLanguageVoice)
                {
                    bool useDefault=voice==null;
                    if(await SpeakBuffered(text,(part,segmentToken)=>Task.Run(
                        ()=>TrySynthesizeWindowsVoice(part,language.Code,useDefault,segmentToken),segmentToken),token,language))return;
                }
                token.ThrowIfCancellationRequested();
                if(voice==null)throw SystemVoiceUnavailable(language);
                if(PlaybackGain.Linear(currentVolume)<=1.0)
                {
                    foreach(string part in SpeechParts(text))
                        await SpeakWithSystemVoice(voice,part,token,true);
                    return;
                }
                await SpeakBuffered(text,async (part,segmentToken)=>
                {
                    using(var wave=new MemoryStream())
                    {
                        voice.SetOutputToWaveStream(wave);
                        try{await SpeakWithSystemVoice(voice,part,segmentToken,false);}
                        finally{voice.SetOutputToNull();}
                        return wave.ToArray();
                    }
                },token,language);
            }
        }
        private static SpeechSynthesizer OpenSystemVoice(LanguageSelection language,string requestedVoice,bool automatic,out bool hasLanguageVoice)
        {
            SpeechSynthesizer voice=null;
            hasLanguageVoice=false;
            try
            {
                voice=new SpeechSynthesizer();
                var enabledVoices=voice.GetInstalledVoices().Where(v=>v.Enabled).ToArray();
                string culture=SpeechLanguagePolicy.SelectCulture(language.Code,enabledVoices.Select(v=>v.VoiceInfo.Culture.Name));
                var selectedVoice=enabledVoices.FirstOrDefault(v=>String.Equals(v.VoiceInfo.Culture.Name,culture,StringComparison.Ordinal));
                if(!automatic)voice.SelectVoice(requestedVoice);
                else if(selectedVoice!=null)voice.SelectVoice(selectedVoice.VoiceInfo.Name);
                voice.SetOutputToDefaultAudioDevice();
                hasLanguageVoice=selectedVoice!=null;
                return voice;
            }
            catch(Exception error)
            {
                if(voice!=null)voice.Dispose();
                // System.Speech can throw while looking up the default output token.
                if(!(error is InvalidOperationException||error is COMException||error is NullReferenceException))throw;
                if(!automatic)throw SystemVoiceUnavailable(language,error);
                return null;
            }
        }
        private static InvalidOperationException SystemVoiceUnavailable(LanguageSelection language,Exception error=null)
        {
            return new InvalidOperationException(TextResources.Get("speechOutput.speakSystem.languageUnavailable",language),error);
        }
        private static byte[] TrySynthesizeWindowsVoice(string text,string language,bool useDefault,CancellationToken token)
        {
            const string prefix="Windows.Media.SpeechSynthesis.";
            try
            {
                var synthesizerType=WindowsMediaRuntime.WinRtType(prefix+"SpeechSynthesizer");
                var voiceType=WindowsMediaRuntime.WinRtType(prefix+"VoiceInformation");
                var voices=((IEnumerable)WindowsMediaRuntime.Property(synthesizerType,"AllVoices",null)).Cast<object>()
                    .Select(voice=>new{Voice=voice,Language=(string)WindowsMediaRuntime.Property(voiceType,"Language",voice)}).ToArray();
                var culture=SpeechLanguagePolicy.SelectCulture(language,voices.Select(voice=>voice.Language));
                var matching=voices.FirstOrDefault(voice=>String.Equals(voice.Language,culture,StringComparison.Ordinal));
                if(matching==null&&!useDefault)return null;
                var runtime=new WindowsMediaRuntime(token);
                var synthesizer=Activator.CreateInstance(synthesizerType);
                try
                {
                    if(matching!=null)WindowsMediaRuntime.Invoke(synthesizerType.GetProperty("Voice").GetSetMethod(),synthesizer,matching.Voice);
                    var audio=runtime.Await(synthesizerType,"SynthesizeTextToStreamAsync",synthesizer,text);
                    try
                    {
                        using(var input=runtime.OpenForRead(audio))
                        using(var wave=new MemoryStream())
                        {
                            input.CopyTo(wave);
                            token.ThrowIfCancellationRequested();
                            var bytes=wave.ToArray();
                            int offset,length;bool pcm16;
                            return TryGetWaveData(bytes,out offset,out length,out pcm16)?bytes:null;
                        }
                    }
                    finally {WindowsMediaRuntime.Dispose(audio);}
                }
                finally {WindowsMediaRuntime.Dispose(synthesizer);}
            }
            catch(Exception error)
            {
                if(!(error is COMException||error is InvalidOperationException||error is TypeLoadException||error is MissingMemberException
                    ||error is IOException||error is NotSupportedException||error is UnauthorizedAccessException||error is TargetInvocationException))throw;
                token.ThrowIfCancellationRequested();
                return null;
            }
        }
        private static bool TryGetWaveData(byte[] wave,out int sampleOffset,out int sampleLength,out bool pcm16)
        {
            sampleOffset=sampleLength=0;
            pcm16=false;
            if(!WaveData.IsWave(wave))return false;
            int pcmBlockSize=0;
            for(int offset=12;offset<=wave.Length-8;)
            {
                int length=BitConverter.ToInt32(wave,offset+4);
                if(length<0||length>wave.Length-offset-8)return false;
                int contentOffset=offset+8;
                if(wave[offset]=='f'&&wave[offset+1]=='m'&&wave[offset+2]=='t'&&wave[offset+3]==' '&&length>=16)
                {
                    int channels=BitConverter.ToUInt16(wave,contentOffset+2);
                    int blockSize=BitConverter.ToUInt16(wave,contentOffset+12);
                    pcmBlockSize=channels>0&&blockSize==channels*2&&BitConverter.ToUInt16(wave,contentOffset+14)==16
                        &&IsPcmFormat(wave,contentOffset,length)?blockSize:0;
                }
                if(wave[offset]=='d'&&wave[offset+1]=='a'&&wave[offset+2]=='t'&&wave[offset+3]=='a')
                {
                    sampleOffset=contentOffset;sampleLength=length;
                    pcm16=pcmBlockSize>0&&length%pcmBlockSize==0;
                    return length>0;
                }
                long next=(long)offset+8+length+(length&1);
                if(next>wave.Length)return false;
                offset=(int)next;
            }
            return false;
        }
        private static bool IsPcmFormat(byte[] wave,int offset,int length)
        {
            int format=BitConverter.ToUInt16(wave,offset);
            if(format==1)return true;
            if(format!=0xfffe||length<40||BitConverter.ToUInt16(wave,offset+16)<22||BitConverter.ToUInt16(wave,offset+18)!=16)return false;
            var subFormat=new byte[16];Buffer.BlockCopy(wave,offset+24,subFormat,0,subFormat.Length);
            return new Guid(subFormat)==new Guid("00000001-0000-0010-8000-00aa00389b71");
        }
        private int NativeVoiceVolume(){return (int)Math.Round(Math.Min(1.0,PlaybackGain.Linear(currentVolume))*100);}
        private static double MediaVolume(double requestedGain,double bakedGain){return Math.Min(1.0,requestedGain/bakedGain);}
        private async Task SpeakWithSystemVoice(SpeechSynthesizer voice,string text,CancellationToken token,bool directOutput)
        {
            if(directOutput)activeVoice=voice;
            var completion=new TaskCompletionSource<bool>();
            EventHandler<SpeakCompletedEventArgs> done=delegate(object sender,SpeakCompletedEventArgs e){if(e.Cancelled)completion.TrySetCanceled();else if(e.Error!=null)completion.TrySetException(new InvalidOperationException(TextResources.Get("speechOutput.speakSystem.completionTrySetException")));else completion.TrySetResult(true);};
            voice.SpeakCompleted+=done;
            try
            {
                voice.Volume=directOutput?NativeVoiceVolume():100;
                using(token.Register(delegate {CancelOnUi(token,completion,delegate {if(Object.ReferenceEquals(activeVoice,voice))voice.SpeakAsyncCancelAll();});}))
                {token.ThrowIfCancellationRequested();voice.SpeakAsync(text);await completion.Task;}
            }
            finally
            {if(Object.ReferenceEquals(activeVoice,voice))activeVoice=null;voice.SpeakCompleted-=done;voice.SpeakAsyncCancelAll();}
        }
        private async Task PlayWave(byte[] bytes,int volume,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            double gain=PlaybackGain.Linear(volume),waveGain=1.0;
            int offset,length;bool pcm16;
            if(gain>1.0&&TryGetWaveData(bytes,out offset,out length,out pcm16)&&pcm16)
            {
                await Task.Run(()=>PlaybackGain.AmplifyPcm16(bytes,offset,length,gain),token);
                token.ThrowIfCancellationRequested();
                waveGain=gain;
            }
            Directory.CreateDirectory(cacheDirectory);string file=Path.Combine(cacheDirectory,"reply-"+Guid.NewGuid().ToString("N")+".wav");File.WriteAllBytes(file,bytes);
            var player=new MediaPlayer();activePlayer=player;activeWaveGain=waveGain;
            player.Volume=MediaVolume(PlaybackGain.Linear(currentVolume),activeWaveGain);
            var completion=new TaskCompletionSource<bool>();
            player.MediaOpened+=delegate {if(!token.IsCancellationRequested && Object.ReferenceEquals(activePlayer,player))player.Play();};
            player.MediaEnded+=delegate {completion.TrySetResult(true);};player.MediaFailed+=delegate {completion.TrySetException(new InvalidOperationException(TextResources.Get("speechOutput.playWave.completionTrySetException")));};
            try
            {
                using(token.Register(delegate {CancelOnUi(token,completion,delegate {if(Object.ReferenceEquals(activePlayer,player))player.Stop();});}))
                {token.ThrowIfCancellationRequested();player.Open(new Uri(file));await completion.Task;}
            }
            finally
            {if(Object.ReferenceEquals(activePlayer,player)){activePlayer=null;activeWaveGain=1.0;}player.Close();try{File.Delete(file);}catch(IOException){}catch(UnauthorizedAccessException){}}
        }
        public void Stop()
        {
            var reading=active;
            if(reading==null)return;
            try{reading.Cancel();}catch(ObjectDisposedException){return;}
            if(!dispatcher.CheckAccess()||!ReferenceEquals(active,reading))return;
            if(activePlayer!=null)activePlayer.Stop();
            if(activeVoice!=null)activeVoice.SpeakAsyncCancelAll();
        }
        public void Dispose(){if(disposed)return;disposed=true;Stop();}
    }
}
