using System;
using MonoMod.ModInterop;

namespace Celeste.Mod.MapTimeDisplay;

[ModImportName("CollabUtils2.LobbyHelper")]
internal static class CollabUtilsLobbyHelper {
    public static Func<string, bool>? IsCollabLobby;
}
