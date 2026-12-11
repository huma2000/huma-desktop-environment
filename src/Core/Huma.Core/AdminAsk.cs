namespace Huma.Core;

/// <summary>What HDE asks before it starts its helper for windows run as administrator (<see cref="AdminWindows"/>).</summary>
public static class AdminAsk
{
    public static bool Ask() => ConfirmDialog.Ask(Loc.Get("HumaAdminTitle"), Loc.Get("HumaAdminConfirm"));
}
