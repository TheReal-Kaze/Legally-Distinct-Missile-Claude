using Rocket.API;
using Rocket.Core;
using Rocket.Core.Plugins;
using Rocket.Unturned.Chat;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Rocket.Unturned.Commands
{
    public class CommandRM : IRocketCommand
    {
        private static readonly Dictionary<string, RmSession> sessions = new Dictionary<string, RmSession>();
        private static readonly TimeSpan SessionTimeout = TimeSpan.FromSeconds(30);

        private class RmSession
        {
            public List<IRocketPlugin> Plugins;
            public DateTime Expiry;
        }

        public AllowedCaller AllowedCaller => AllowedCaller.Both;
        public string Name => "rm";
        public string Help => "Plugin management: list and reload";
        public string Syntax => "<list> | <number> | reload";
        public List<string> Aliases => new List<string>();
        public List<string> Permissions => new List<string> { "rocket.rm" };

        public void Execute(IRocketPlayer caller, string[] command)
        {
            if (command.Length == 0)
            {
                ShowList(caller);
                return;
            }

            string arg = command[0].ToLower();

            if (arg == "list")
            {
                ShowList(caller);
                return;
            }

            if (arg == "reload")
            {
                if (caller != null && !caller.HasPermission("rocket.reload")) return;
                UnturnedChat.Say(caller, U.Translate("command_rm_reloading_all"), Color.yellow);
                R.Plugins.Reload();
                UnturnedChat.Say(caller, U.Translate("command_rm_done"), Color.green);
                return;
            }

            if (!int.TryParse(arg, out int selection))
            {
                UnturnedChat.Say(caller, U.Translate("command_rm_invalid"));
                return;
            }

            string callerId = caller?.Id ?? "Console";

            if (!sessions.TryGetValue(callerId, out RmSession session) || DateTime.Now > session.Expiry)
            {
                sessions.Remove(callerId);
                UnturnedChat.Say(caller, U.Translate("command_rm_no_session"));
                return;
            }

            sessions.Remove(callerId);

            if (selection == 0)
            {
                UnturnedChat.Say(caller, U.Translate("command_rm_cancelled"));
                return;
            }

            if (caller != null && !caller.HasPermission("rocket.reload")) return;

            if (arg == "00")
            {
                UnturnedChat.Say(caller, U.Translate("command_rm_reloading_all"), Color.yellow);
                R.Plugins.Reload();
                UnturnedChat.Say(caller, U.Translate("command_rm_done"), Color.green);
                return;
            }

            if (selection < 1 || selection > session.Plugins.Count)
            {
                UnturnedChat.Say(caller, U.Translate("command_rm_invalid"));
                return;
            }

            IRocketPlugin plugin = session.Plugins[selection - 1];
            UnturnedChat.Say(caller, U.Translate("command_rm_reloading", plugin.Name), Color.yellow);
            R.Plugins.ReloadSinglePlugin(plugin.Name);
            UnturnedChat.Say(caller, U.Translate("command_rm_done"), Color.green);
        }

        private void ShowList(IRocketPlayer caller)
        {
            List<IRocketPlugin> plugins = R.Plugins.GetPlugins();
            string callerId = caller?.Id ?? "Console";

            sessions[callerId] = new RmSession
            {
                Plugins = plugins,
                Expiry = DateTime.Now + SessionTimeout
            };

            UnturnedChat.Say(caller, "=== Plugins ===", Color.cyan);

            for (int i = 0; i < plugins.Count; i++)
            {
                var p = plugins[i];
                string status;
                Color color;
                switch (p.State)
                {
                    case PluginState.Loaded:
                        status = "Loaded";
                        color = Color.green;
                        break;
                    case PluginState.Failure:
                        status = "Failure";
                        color = Color.red;
                        break;
                    case PluginState.Cancelled:
                        status = "Cancelled";
                        color = Color.red;
                        break;
                    default:
                        status = "Unloaded";
                        color = Color.gray;
                        break;
                }

                UnturnedChat.Say(caller, $"[{i + 1}] {p.Name} - {status}", color);
            }

            UnturnedChat.Say(caller, "/rm 00=reload all, 0=cancel, N=reload plugin", Color.yellow);
        }
    }
}
