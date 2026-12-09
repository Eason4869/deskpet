using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Dafeiyu
{
    internal sealed class CompanionSwitchMist
    {
        readonly HolidayTransition transition=new HolidayTransition();
        TaskCompletionSource<bool> covered;
        long request;
        internal bool Active {get{return transition.Active;}}
        internal IList<HolidayCloud> Clouds {get{return transition.Clouds;}}

        internal async Task CoverAsync(long selection,string target,CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            Finish();
            request=selection;
            covered=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var ready=covered.Task;
            transition.Start(target,true);
            // The desktop may stop rendering when occluded. Keep selection usable in that case.
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                var fallback=Task.Delay(TimeSpan.FromSeconds(1.2),timeout.Token);
                var finished=await Task.WhenAny(ready,fallback);
                cancel.ThrowIfCancellationRequested();
                if(finished==fallback)Finish(selection);
                timeout.Cancel();
            }
        }

        internal void Advance(double seconds)
        {
            transition.Advance(seconds);
            if(transition.TakeCommit())covered.TrySetResult(true);
        }

        internal void Finish(long? selection=null)
        {
            if(selection.HasValue && selection.Value!=request)return;
            transition.FinishImmediately();transition.TakeCommit();
            if(covered!=null){covered.TrySetResult(true);covered=null;}
        }
    }
}
