using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LumenVPN {
    internal static class Latency {
        internal const long Failed=-1, Timeout=-2;
        internal static IEnumerable<Profile> Order(IEnumerable<Profile> profiles,IDictionary<string,long> delays) {
            return profiles.OrderBy(profile=>{
                long delay;
                return !delays.TryGetValue(profile.Key,out delay)?2:delay<0?1:0;
            }).ThenBy(profile=>{
                long delay;
                return delays.TryGetValue(profile.Key,out delay) && delay>=0?delay:0;
            }).ThenBy(profile=>profile.Label,StringComparer.CurrentCultureIgnoreCase);
        }
        internal static async Task Measure(string binary,Profile[] profiles,Uri uri,Action<Profile,long> progress,CancellationToken token) {
            var next=-1;
            var workers=Enumerable.Range(0,Math.Min(3,profiles.Length)).Select(async worker=>{
                while(true) {
                    token.ThrowIfCancellationRequested();
                    var index=Interlocked.Increment(ref next);
                    if(index>=profiles.Length)return;
                    var profile=profiles[index];
                    var delay=await MeasureOne(binary,profile,uri,token);
                    token.ThrowIfCancellationRequested();
                    progress(profile,delay);
                }
            }).ToArray();
            await Task.WhenAll(workers);
        }
        private static async Task<long> MeasureOne(string binary,Profile profile,Uri uri,CancellationToken token) {
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                deadline.CancelAfter(TimeSpan.FromSeconds(15));
                try {
                    return await Task.Run(async ()=>{
                        using(var test=await Core.Start(binary,profile,Core.FreePort(),deadline.Token).ConfigureAwait(false))
                            return await test.Probe(uri,deadline.Token).ConfigureAwait(false);
                    },deadline.Token).ConfigureAwait(false);
                } catch(OperationCanceledException) {token.ThrowIfCancellationRequested();return Timeout;}
                catch(Exception) {token.ThrowIfCancellationRequested();return Failed;}
            }
        }
    }
}
