using Rocket.API;
using Rocket.API.Serialisation;
using Rocket.Core.Assets;
using Rocket.Core.Logging;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Rocket.Core.Permissions
{
    public sealed class RocketPermissionsManager : IRocketPermissionsProvider
    {
        private RocketPermissionsHelper helper;

        public void Initialize()
        {
            try
            {
                if (R.Settings.Instance.WebPermissions.Enabled)
                {
                    helper = new RocketPermissionsHelper(new WebXMLFileAsset<RocketPermissions>(new Uri(R.Settings.Instance.WebPermissions.Url + "?instance=" + R.Implementation.InstanceId)));
                    R.Instance.StartCoroutine(WebPermissionsPollingCoroutine());
                }
                else
                {
                    helper = new RocketPermissionsHelper(new XMLFileAsset<RocketPermissions>(Environment.PermissionFile));
                }
            }
            catch (Exception ex)
            {
                Logging.Logger.LogException(ex);
            }
        }

        private IEnumerator WebPermissionsPollingCoroutine()
        {
            while (true)
            {
                float interval = R.Settings.Instance.WebPermissions.Interval;
                if (interval <= 0) yield break;

                yield return new WaitForSeconds(interval);

                try
                {
                    helper.permissions.Load((IAsset<RocketPermissions> asset) => { });
                }
                catch (Exception ex)
                {
                    Logging.Logger.LogException(ex);
                }
            }
        }

        public void Reload()
        {
            helper.permissions.Load();
        }

        public bool HasPermission(IRocketPlayer player, List<string> permissions)
        {
            return helper.HasPermission(player, permissions);
        }

        public List<RocketPermissionsGroup> GetGroups(IRocketPlayer player, bool includeParentGroups)
        {
            return helper.GetGroups(player, includeParentGroups);
        }

        public List<Permission> GetPermissions(IRocketPlayer player)
        {
            return helper.GetPermissions(player);
        }

        public List<Permission> GetPermissions(IRocketPlayer player,List<string> requestedPermissions)
        {
            return helper.GetPermissions(player, requestedPermissions);
        }

        public RocketPermissionsProviderResult AddPlayerToGroup(string groupId,IRocketPlayer player)
        {
            return helper.AddPlayerToGroup(groupId,player);
        }

        public RocketPermissionsProviderResult RemovePlayerFromGroup(string groupId, IRocketPlayer player)
        {
            return helper.RemovePlayerFromGroup(groupId, player);
        }

        public RocketPermissionsGroup GetGroup(string groupId)
        {
            return helper.GetGroup(groupId);
        }

        public RocketPermissionsProviderResult SaveGroup(RocketPermissionsGroup group)
        {
            return helper.SaveGroup(group);
        }

        public RocketPermissionsProviderResult AddGroup(RocketPermissionsGroup group)
        {
            return helper.AddGroup(group);
        }

        public RocketPermissionsProviderResult DeleteGroup(RocketPermissionsGroup group)
        {
            return helper.DeleteGroup(group.Id);
        }

        public RocketPermissionsProviderResult DeleteGroup(string groupId)
        {
            return helper.DeleteGroup(groupId);
        }
    }
}
