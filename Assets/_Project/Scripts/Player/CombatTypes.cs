using System;
using UnityEngine;

namespace Strikezone.Core
{
    public enum TeamId
    {
        None = 0,
        Alpha = 1,
        Bravo = 2,
        Zombies = 3
    }

    public enum GameModeType
    {
        ZombieSurvival = 0,
        TeamDeathmatch = 1,
        FreeForAll = 2,
        CaptureTheFlag = 3
    }

    public enum PowerUpType
    {
        MaxAmmo = 0,
        InstaKill = 1,
        DoublePoints = 2
    }

    public struct DamageInfo
    {
        public float Amount;
        public Vector3 HitPoint;
        public Vector3 HitNormal;
        public Vector3 SourcePosition;
        public GameObject Attacker;
        public string AttackerName;
        public TeamId AttackerTeam;
        public string WeaponName;
        public bool IsHeadshot;
        public bool IsExplosion;
    }

    public interface IDamageable
    {
        string DisplayName { get; }
        TeamId Team { get; }
        bool IsAlive { get; }
        Transform Transform { get; }
        void ApplyDamage(DamageInfo info);
    }

    public interface IInteractable
    {
        string GetPromptText(GameObject interactor);
        bool CanInteract(GameObject interactor);
        void Interact(GameObject interactor);
    }

    [Serializable]
    public class CombatantRecord
    {
        public string Id;
        public string Callsign;
        public TeamId Team;
        public bool IsBot;
        public bool IsLocalPlayer;
        public int Kills;
        public int Deaths;
        public int Assists;
        public int Score;
        public int Captures;
        public int PingMs = 24;
    }
}
