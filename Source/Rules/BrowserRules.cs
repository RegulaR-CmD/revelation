using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
#if PACKAGED
using static Revelation.Native;
namespace Revelation;
#else
using static Native;
#endif

internal sealed partial class Rules
{
    void RegisterBrowsers()
    {
        browsers[Join(local,@"Google\Chrome\User Data")]="Chrome";
        browsers[Join(local,@"Microsoft\Edge\User Data")]="Microsoft Edge";
        browsers[Join(local,@"BraveSoftware\Brave-Browser\User Data")]="Brave";
        browsers[Join(local,@"Vivaldi\User Data")]="Vivaldi";
        browsers[Join(local,@"Yandex\YandexBrowser\User Data")]="Яндекс Браузер";
    }
    internal Rule CacheAt(string p)
    {
        Rule r; if(caches.TryGetValue(p,out r)) return r;
        var profile=Parent(p);
        if(CI.Equals(Parent(profile),Join(local,@"Microsoft\VisualStudio")) && CI.Equals(Leaf(p),"ComponentModelCache"))
            return new Rule(p,"Visual Studio · компоненты",BuildRisk,"\uE950",false,Kind.Cache);
        if(CI.Equals(Parent(profile),Join(local,"JetBrains")) && CI.Equals(Leaf(p),"caches"))
            return new Rule(p,"JetBrains · кэш",BuildRisk,"\uE950",false,Kind.Cache);
        if(CI.Equals(profile,Join(local,@"EpicGamesLauncher\Saved")) && Leaf(p).StartsWith("webcache_",StringComparison.OrdinalIgnoreCase))
            return new Rule(p,"Epic Games · webcache",BrowserRisk,"\uE950",false,Kind.Cache);
        var browser=Parent(profile);
        var name=Leaf(p);
        string app;
        if(browsers.TryGetValue(browser,out app))
        {
            var id=Leaf(profile);
            if(CI.Equals(id,"Default") || (id.StartsWith("Profile ",StringComparison.OrdinalIgnoreCase) && id.Length>8 && id.Substring(8).All(char.IsDigit)))
                if(CI.Equals(name,"Cache") || CI.Equals(name,"Code Cache") || CI.Equals(name,"GPUCache"))
                    return new Rule(p,app+" · "+id+" · "+name,BrowserRisk,"\uE774",true,Kind.Cache);
        }
        if(CI.Equals(browser,Join(local,@"Mozilla\Firefox\Profiles")) && CI.Equals(name,"cache2"))
            return new Rule(p,"Firefox · "+Leaf(profile),BrowserRisk,"\uE774",true,Kind.Cache);
        return null;
    }
}
