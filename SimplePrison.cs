using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Terraria;
using TerrariaApi.Server;
using TShockAPI;

[ApiVersion(2, 1)]
public class SimplePrison : TerrariaPlugin
{
    public override string Name => "SimplePrison";
    public override string Author => "Gemini";
    public override string Description => "Тюрьма с поддержкой оффлайн-посадки";
    public override Version Version => new Version(1, 7, 0);

    private readonly int[] prisonBuffs = { 32, 22, 23, 33, 80, 199, 103, 137 };
    private string configPath = Path.Combine(TShock.SavePath, "prison_data.json");
    private Dictionary<string, long> prisoners = new Dictionary<string, long>();

    public SimplePrison(Main game) : base(game) { }

    public override void Initialize()
    {
        LoadData();
        var prisonCommand = new Command(PrisonCommand, "prison");
        prisonCommand.Permissions.Add("prison.manage");
        Commands.ChatCommands.Add(prisonCommand);
        
        ServerApi.Hooks.NetGreetPlayer.Register(this, OnGreetPlayer);
        ServerApi.Hooks.GameUpdate.Register(this, OnUpdate);
    }

    private void PrisonCommand(CommandArgs args)
    {
        if (args.Parameters.Count < 2)
        {
            args.Player.SendErrorMessage("Использование: /prison add <имя> [мин] или /prison del <имя>");
            return;
        }

        string action = args.Parameters[0].ToLower();
        string targetName = args.Parameters[1];
        
        // Пытаемся найти игрока онлайн
        var foundPlayers = TSPlayer.FindByNameOrID(targetName);
        TSPlayer? onlineTarget = foundPlayers.Count > 0 ? foundPlayers[0] : null;

        // Если игрок онлайн, берем его точное имя, если нет - используем введенное админом
        string finalName = onlineTarget != null ? onlineTarget.Name : targetName;

        if (action == "add")
        {
            long expireTime = 0;
            string durationText = "пожизненно";

            if (args.Parameters.Count > 2 && int.TryParse(args.Parameters[2], out int minutes))
            {
                expireTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + (minutes * 60);
                durationText = $"на {minutes} мин.";
            }

            prisoners[finalName] = expireTime;
            SaveData();

            if (onlineTarget != null)
            {
                TeleportToPrison(onlineTarget);
                ApplyPrisonBuffs(onlineTarget);
                TSPlayer.All.SendInfoMessage($"[Правосудие] Игрок {finalName} отправлен в тюрьму {durationText}!");
            }
            else
            {
                args.Player.SendSuccessMessage($"{finalName} (оффлайн) будет посажен в тюрьму при входе {durationText}.");
                TSPlayer.All.SendInfoMessage($"[Правосудие] Игрок {finalName} заочно приговорен к тюрьме {durationText}!");
            }
        }
        else if (action == "del")
        {
            if (prisoners.Remove(finalName))
            {
                SaveData();
                if (onlineTarget != null) ReleasePlayer(onlineTarget);
                TSPlayer.All.SendInfoMessage($"[Правосудие] Игрок {finalName} был освобожден.");
            }
            else
            {
                args.Player.SendErrorMessage("Игрок не найден в списке заключенных.");
            }
        }
    }

    private void OnUpdate(EventArgs args)
    {
        if (Main.GameUpdateCount % 120 == 0) ProcessPrisoners(false);
        if (Main.GameUpdateCount % 3600 == 0) ProcessPrisoners(true);
    }

    private void ProcessPrisoners(bool sendTimeMessage)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var toRelease = new List<string>();

        foreach (var entry in prisoners)
        {
            var player = TShock.Players.FirstOrDefault(p => p != null && p.Active && p.Name == entry.Key);
            if (player == null) continue;

            if (entry.Value != 0 && now >= entry.Value)
            {
                toRelease.Add(entry.Key);
                continue;
            }

            ApplyPrisonBuffs(player);
            if (sendTimeMessage)
            {
                if (entry.Value == 0) player.SendInfoMessage("Ваш срок: пожизненный.");
                else player.SendInfoMessage($"Осталось сидеть: {(entry.Value - now) / 60} мин.");
            }

            var region = TShock.Regions.GetRegionByName("prison");
            if (region != null && !region.Area.Contains(player.TileX, player.TileY)) TeleportToPrison(player);
        }

        foreach (var name in toRelease)
        {
            prisoners.Remove(name);
            SaveData();
            var p = TShock.Players.FirstOrDefault(x => x != null && x.Name == name);
            if (p != null)
            {
                ReleasePlayer(p);
                TSPlayer.All.SendInfoMessage($"[Правосудие] Срок игрока {p.Name} истек.");
            }
        }
    }

    private void ApplyPrisonBuffs(TSPlayer player) { foreach (int id in prisonBuffs) player.SetBuff(id, 600); }

    private void ReleasePlayer(TSPlayer player)
    {
        foreach (int id in prisonBuffs) player.SetBuff(id, 0);
        player.Spawn(PlayerSpawnContext.SpawningIntoWorld);
    }

    private void TeleportToPrison(TSPlayer player)
    {
        var region = TShock.Regions.GetRegionByName("prison");
        if (region != null) player.Teleport(region.Area.Center.X * 16, region.Area.Center.Y * 16);
    }

    private void OnGreetPlayer(GreetPlayerEventArgs args)
    {
        var player = TShock.Players[args.Who];
        if (player != null && prisoners.ContainsKey(player.Name))
        {
            TeleportToPrison(player);
            player.SendErrorMessage("Вы были посажены в тюрьму, пока находились вне игры.");
        }
    }

    private void SaveData()
    {
        string json = JsonSerializer.Serialize(prisoners, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(configPath, json);
    }

    private void LoadData()
    {
        if (File.Exists(configPath))
        {
            try {
                string json = File.ReadAllText(configPath);
                prisoners = JsonSerializer.Deserialize<Dictionary<string, long>>(json) ?? new Dictionary<string, long>();
            } catch { prisoners = new Dictionary<string, long>(); }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ServerApi.Hooks.NetGreetPlayer.Deregister(this, OnGreetPlayer);
            ServerApi.Hooks.GameUpdate.Deregister(this, OnUpdate);
        }
        base.Dispose(disposing);
    }
}
