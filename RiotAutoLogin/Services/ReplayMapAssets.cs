using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RiotAutoLogin.Services;

internal static class ReplayMapAssets
{
    // Pin terrain and monster portraits to the supported replay profile. These
    // are cosmetic asset requests, without a match ID or Riot API key.
    private const string Root="https://raw.communitydragon.org/16.23/game/assets/";
    internal static readonly IReadOnlyDictionary<string,string> Paths=new Dictionary<string,string>
    {
        ["Map"]="maps/info/map11/2dlevelminimap_base_baron1.png",
        ["Blue Buff"]="characters/sru_blue/hud/bluesentinel_circle.png",
        ["Red Buff"]="characters/sru_red/hud/brambleback_circle.png",
        ["Gromp"]="characters/sru_gromp/hud/gromp_circle.png",
        ["Wolves"]="characters/sru_murkwolf/hud/greatermurkwolf_circle.png",
        ["Raptors"]="characters/sru_razorbeak/hud/razorbeak_circle.png",
        ["Krugs"]="characters/sru_krug/hud/ancientkrug_circle.png",
        ["Dragon"]="characters/sru_dragon/hud/dragon_circle.png"
    };
    private static readonly SemaphoreSlim Downloads=new(4);
    internal static async Task<ImageSource?> GetAsync(string name,CancellationToken token)
    {
        if(!Paths.TryGetValue(name,out var path))return null;
        await Downloads.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var image=await Task.Run(()=>DataDragonService.DownloadImageAsync(Root+path),token).ConfigureAwait(false);
            // Corrupt cache entries cannot be mistaken for a usable minimap.
            if(name=="Map"&&image is not {PixelWidth:>=256,PixelHeight:>=256})return null;
            if(name=="Map"&&image!.PixelWidth!=image.PixelHeight)return null;
            return image;
        }
        finally {Downloads.Release();}
    }
}
