'use client';

import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  createMultiplayerRoom,
  fetchActiveRooms,
  fetchModeLeaderboard,
  fetchWeaponConfigs,
  supabase
} from '../lib/supabase';

const GAME_MODES = [
  {
    id: 'zombies',
    label: 'Zombies Survival',
    short: 'ZOMBIES',
    code: 'OP-01 // UNDEAD CONTAINMENT',
    summary:
      'Survive escalating undead waves across ruined Outpost Vanguard. Earn points per hit and kill, unlock glowing F-key Wall-Buys, roll the 950-pt Mystery Box, upgrade firearms at the 5,000-pt Pack-a-Punch station, and claim Max Ammo, Insta-Kill, and Double Points drops.',
    winRule: 'ENDLESS WAVES · GLOBAL MAX WAVE RANKING'
  },
  {
    id: 'tdm',
    label: 'Team Deathmatch',
    short: '5v5 TDM',
    code: 'OP-02 // TASK FORCE CLASH',
    summary:
      '5v5 Alpha vs Bravo tactical urban combat through bombed-out streets, multi-floor ruins, and armored vehicle cover. Seamless drop-in NavMesh AI bots fill open slots alongside real players in 6-character rooms.',
    winRule: '5v5 ALPHA VS BRAVO · FIRST TO 50 KILLS'
  },
  {
    id: 'ffa',
    label: 'Free For All',
    short: 'FFA',
    code: 'OP-03 // LONE WOLF PROTOCOL',
    summary:
      '8 combatants, zero allies. Control rooftops, alleyways, and sightlines using instant 1st-Person ADS / M24 Sniper Scope and V-key 3rd-Person Over-the-Shoulder tactical camera switching.',
    winRule: '8 COMBATANTS · FIRST TO 25 KILLS'
  },
  {
    id: 'ctf',
    label: 'Capture The Flag',
    short: 'CTF',
    code: 'OP-04 // HIGH-VALUE EXTRACTION',
    summary:
      'Breach enemy territory, seize their flag, and sprint back to friendly HQ while marked on tactical HUD telemetry. Eliminate enemy carriers and touch dropped flags to return them.',
    winRule: 'SQUAD OBJECTIVE · FIRST TO 3 CAPTURES'
  }
];

const CONTROLS = [
  { key: 'W A S D', action: 'Tactical Movement' },
  { key: 'LEFT SHIFT', action: 'Combat Sprint' },
  { key: 'C / LEFT CTRL', action: 'Crouch / Low Profile' },
  { key: 'SPACE', action: 'Jump / Vault' },
  { key: 'MOUSE + LMB', action: 'Aim & Primary Fire' },
  { key: 'RMB (HOLD)', action: 'ADS Zoom / M24 Sniper Scope' },
  { key: 'V', action: 'Toggle 1st-Person POV ↔ 3rd-Person OTS' },
  { key: 'R', action: 'Tactical Reload' },
  { key: '1 — 5', action: 'Switch Loadout Weapon' },
  { key: 'G', action: 'Throw M67 Frag Grenade' },
  { key: 'F', action: 'Interact / Wall-Buy / Mystery Box / PaP' },
  { key: 'TAB / ESC', action: 'Live Scoreboard / Pause Menu' }
];

const FALLBACK_WEAPONS = [
  {
    key: 'weapon_m4a1',
    display_name: 'M4A1 Tactical',
    role: 'Assault Rifle',
    payload: { damage: 32, fire_rate_rpm: 750, mag_size: 30, reserve_ammo: 180, headshot_multiplier: 1.6, wall_buy_cost: 1200 }
  },
  {
    key: 'weapon_mp5sd',
    display_name: 'MP5-SD',
    role: 'Suppressed SMG',
    payload: { damage: 25, fire_rate_rpm: 880, mag_size: 32, reserve_ammo: 192, headshot_multiplier: 1.45, wall_buy_cost: 1000 }
  },
  {
    key: 'weapon_m870',
    display_name: 'M870 Breacher',
    role: '8-Pellet Combat Shotgun',
    payload: { damage_per_pellet: 18, pellets: 8, fire_rate_rpm: 78, mag_size: 8, reserve_ammo: 48, wall_buy_cost: 1500 }
  },
  {
    key: 'weapon_m24',
    display_name: 'M24 Marksman',
    role: 'Bolt-Action Sniper (Scope)',
    payload: { damage: 98, fire_rate_rpm: 48, mag_size: 5, reserve_ammo: 35, headshot_multiplier: 2.5, wall_buy_cost: 2000 }
  },
  {
    key: 'weapon_m1911',
    display_name: 'M1911 Tactical',
    role: 'Sidearm Pistol',
    payload: { damage: 36, fire_rate_rpm: 420, mag_size: 8, reserve_ammo: 64, headshot_multiplier: 1.75, wall_buy_cost: 500 }
  },
  {
    key: 'weapon_m67_frag',
    display_name: 'M67 Frag Grenade',
    role: 'Lethal Ordnance',
    payload: { max_damage: 185, blast_radius_m: 6.5, fuse_seconds: 3.5, max_carry: 4 }
  }
];

const WEAPON_ROLES = {
  weapon_m4a1: 'Carbine Assault Rifle',
  weapon_mp5sd: 'Integrally Suppressed SMG',
  weapon_m870: '8-Pellet Pump Shotgun',
  weapon_m24: 'Bolt-Action Marksman Sniper',
  weapon_m1911: 'Semi-Auto Tactical Sidearm',
  weapon_m67_frag: 'Timed Fragmentation Ordnance'
};

const WEAPON_ICONS = {
  weapon_m4a1: '/art/hud_m4a1.png',
  weapon_mp5sd: '/art/hud_mp5sd.png',
  weapon_m870: '/art/hud_m870.png',
  weapon_m24: '/art/hud_m24.png',
  weapon_m1911: '/art/hud_m1911.png',
  weapon_m67_frag: '/art/hud_m67_grenade.png'
};

export default function StrikezonePortalPage() {
  const stageRef = useRef(null);
  const iframeRef = useRef(null);

  // Operator Identity & Launch Config
  const [callsign, setCallsign] = useState('GHOST-01');
  const [clanTag, setClanTag] = useState('OPS');
  const [launchMode, setLaunchMode] = useState('zombies');
  const [roomCodeInput, setRoomCodeInput] = useState('');

  // WebGL Launcher State
  const [gameBuildAvailable, setGameBuildAvailable] = useState(false);
  const [checkingBuild, setCheckingBuild] = useState(true);
  const [isDeployed, setIsDeployed] = useState(false);
  const [iframeNonce, setIframeNonce] = useState(0);

  // Supabase Live Data
  const [activeLbMode, setActiveLbMode] = useState('zombies');
  const [leaderboard, setLeaderboard] = useState([]);
  const [loadingLb, setLoadingLb] = useState(true);
  const [rooms, setRooms] = useState([]);
  const [creatingRoom, setCreatingRoom] = useState(false);
  const [roomStatusMsg, setRoomStatusMsg] = useState('');
  const [weapons, setWeapons] = useState(FALLBACK_WEAPONS);
  const [realtimeConnected, setRealtimeConnected] = useState(false);

  // Hydrate identity & URL room code on mount
  useEffect(() => {
    try {
      const savedCallsign = window.localStorage.getItem('strikezone_callsign');
      const savedClan = window.localStorage.getItem('strikezone_clan');
      if (savedCallsign) setCallsign(savedCallsign);
      if (savedClan) setClanTag(savedClan);

      const params = new URLSearchParams(window.location.search);
      const urlRoom = params.get('room');
      const urlMode = params.get('mode');
      if (urlRoom) setRoomCodeInput(urlRoom.toUpperCase().slice(0, 6));
      if (urlMode && GAME_MODES.some((m) => m.id === urlMode)) {
        setLaunchMode(urlMode);
      }
    } catch {}
  }, []);

  // Persist Operator identity to localStorage so Unity WebGL .jslib reads it directly
  useEffect(() => {
    try {
      window.localStorage.setItem('strikezone_callsign', callsign.trim().toUpperCase() || 'GHOST-01');
      window.localStorage.setItem('strikezone_clan', clanTag.trim().toUpperCase() || 'OPS');
      window.localStorage.setItem('strikezone_mode', launchMode);
      if (roomCodeInput.trim().length === 6) {
        window.localStorage.setItem('strikezone_room', roomCodeInput.trim().toUpperCase());
      } else {
        window.localStorage.removeItem('strikezone_room');
      }
    } catch {}
  }, [callsign, clanTag, launchMode, roomCodeInput]);

  // Check whether Unity WebGL build exists at /game/index.html
  const probeWebGlBuild = useCallback(async () => {
    setCheckingBuild(true);
    try {
      const res = await fetch('/game/index.html', { method: 'HEAD', cache: 'no-store' });
      setGameBuildAvailable(res.ok);
    } catch {
      setGameBuildAvailable(false);
    } finally {
      setCheckingBuild(false);
    }
  }, []);

  useEffect(() => {
    probeWebGlBuild();
  }, [probeWebGlBuild]);

  // Load Leaderboard for selected tab
  const loadLeaderboard = useCallback(async (mode) => {
    setLoadingLb(true);
    const rows = await fetchModeLeaderboard(mode, 15);
    setLeaderboard(rows);
    setLoadingLb(false);
  }, []);

  useEffect(() => {
    loadLeaderboard(activeLbMode);
  }, [activeLbMode, loadLeaderboard]);

  // Load Live Weapons & Active Multiplayer Rooms + Subscribe to Supabase Realtime
  const loadRooms = useCallback(async () => {
    const openRooms = await fetchActiveRooms();
    setRooms(openRooms);
  }, []);

  useEffect(() => {
    loadRooms();
    fetchWeaponConfigs().then((rows) => {
      if (rows && rows.length > 0) {
        setWeapons(
          rows.map((r) => ({
            ...r,
            role: WEAPON_ROLES[r.key] || 'Tactical Equipment'
          }))
        );
      }
    });

    const channel = supabase
      .channel('portal-live-telemetry')
      .on(
        'postgres_changes',
        { event: '*', schema: 'public', table: 'leaderboard_entries' },
        () => {
          loadLeaderboard(activeLbMode);
        }
      )
      .on(
        'postgres_changes',
        { event: '*', schema: 'public', table: 'multiplayer_rooms' },
        () => {
          loadRooms();
        }
      )
      .subscribe((status) => {
        setRealtimeConnected(status === 'SUBSCRIBED');
      });

    return () => {
      supabase.removeChannel(channel);
    };
  }, [activeLbMode, loadLeaderboard, loadRooms]);

  const gameIframeSrc = useMemo(() => {
    const qs = new URLSearchParams();
    qs.set('callsign', (callsign || 'GHOST-01').trim().toUpperCase());
    qs.set('clan', (clanTag || 'OPS').trim().toUpperCase());
    qs.set('mode', launchMode);
    if (roomCodeInput.trim().length === 6) {
      qs.set('room', roomCodeInput.trim().toUpperCase());
    }
    if (iframeNonce > 0) {
      qs.set('v', String(iframeNonce));
    }
    return `/game/index.html?${qs.toString()}`;
  }, [callsign, clanTag, launchMode, roomCodeInput, iframeNonce]);

  const handleDeploy = async () => {
    await probeWebGlBuild();
    setIsDeployed(true);
    setTimeout(() => {
      iframeRef.current?.focus();
    }, 150);
  };

  const handleFullscreen = () => {
    const el = stageRef.current;
    if (!el) return;
    if (document.fullscreenElement) {
      document.exitFullscreen().catch(() => {});
    } else if (el.requestFullscreen) {
      el.requestFullscreen().then(() => {
        iframeRef.current?.focus();
      }).catch(() => {});
    }
  };

  const handleCreateRoom = async () => {
    setCreatingRoom(true);
    setRoomStatusMsg('');
    try {
      const code = await createMultiplayerRoom({
        hostCallsign: callsign,
        gameMode: launchMode
      });
      setRoomCodeInput(code);
      setRoomStatusMsg(`ROOM ${code} ONLINE — SHARE CODE OR DEPLOY NOW`);
      await loadRooms();
      if (navigator.clipboard) {
        navigator.clipboard.writeText(code).catch(() => {});
      }
    } catch (err) {
      setRoomStatusMsg(`ROOM CREATION ERROR: ${err.message || 'Check connection'}`);
    } finally {
      setCreatingRoom(false);
    }
  };

  const handleJoinListedRoom = (room) => {
    setRoomCodeInput(room.room_code);
    setLaunchMode(room.game_mode);
    document.getElementById('deploy')?.scrollIntoView({ behavior: 'smooth' });
  };

  return (
    <>
      {/* TOP TACTICAL TELEMETRY BAR */}
      <header className="hud-topbar">
        <div className="hud-topbar-inner">
          <div className="brand-lockup">
            <div className="brand-emblem">SZ</div>
            <div>
              <div className="brand-title">
                STRIKEZONE<span>: OPS</span>
              </div>
              <div className="brand-sub">Outpost Vanguard // Unity 6 Tactical WebGL</div>
            </div>
          </div>

          <nav className="hud-nav">
            <a href="#deploy">Deploy</a>
            <a href="#rooms">6-Char Rooms</a>
            <a href="#leaderboards">Leaderboards</a>
            <a href="#arsenal">Arsenal</a>
            <a href="#intel">Modes &amp; Controls</a>
          </nav>

          <div className="telemetry-pill">
            <span className="pulse-dot" />
            <span>
              SUPABASE {realtimeConnected ? 'REALTIME LIVE' : 'ONLINE'} · EU-WEST-1
            </span>
          </div>
        </div>
      </header>

      <main className="portal-shell">
        {/* HERO & OPERATOR IDENTITY */}
        <section className="hero-banner">
          <div className="tac-panel">
            <div className="section-kicker">// TACTICAL COMBAT OPERATIONS PORTAL</div>
            <img
              src="/art/strikezone_logo.png"
              alt="STRIKEZONE: OPS"
              style={{ maxWidth: '380px', width: '100%', height: 'auto', display: 'block', margin: '0.35rem 0 0.5rem' }}
            />
            <h1 className="hero-headline" style={{ fontSize: 'clamp(1.45rem, 2.4vw, 2.1rem)' }}>
              DROP INTO <span>OUTPOST VANGUARD</span>
            </h1>
            <p className="hero-desc">
              Browser-native 3D tactical FPS powered by Unity 6 URP &amp; Supabase Realtime. Toggle
              instantly between 1st-Person ADS/Sniper Scope and 3rd-Person Over-the-Shoulder combat,
              survive classic Zombies with Mystery Box &amp; Pack-a-Punch, or clash in 6-character
              online rooms with drop-in NavMesh AI bots.
            </p>
            <div className="spec-tags">
              <span className="spec-tag highlight">DUAL POV + 3RD-PERSON (V KEY)</span>
              <span className="spec-tag highlight">ZOMBIES + MYSTERY BOX + PACK-A-PUNCH</span>
              <span className="spec-tag">5v5 TDM · FFA · CTF</span>
              <span className="spec-tag">6 TACTICAL WEAPONS</span>
              <span className="spec-tag">6-CHAR REALTIME MULTIPLAYER ROOMS</span>
            </div>
          </div>

          <div className="tac-panel operator-card">
            <div>
              <div className="section-kicker">// OPERATOR DOSSIER</div>
              <div style={{ fontFamily: 'var(--font-display)', fontSize: '1.2rem', fontWeight: 700, letterSpacing: '0.06em' }}>
                [{clanTag || 'OPS'}] {callsign || 'GHOST-01'}
              </div>
            </div>

            <div className="field-row">
              <div className="field-group">
                <label className="field-label" htmlFor="clan-input">Clan Tag</label>
                <input
                  id="clan-input"
                  className="tac-input"
                  maxLength={6}
                  value={clanTag}
                  onChange={(e) => setClanTag(e.target.value.toUpperCase())}
                  placeholder="OPS"
                />
              </div>
              <div className="field-group">
                <label className="field-label" htmlFor="callsign-input">Operator Callsign</label>
                <input
                  id="callsign-input"
                  className="tac-input"
                  maxLength={24}
                  value={callsign}
                  onChange={(e) => setCallsign(e.target.value.toUpperCase())}
                  placeholder="GHOST-01"
                />
              </div>
            </div>

            <div className="btn-row" style={{ justifyContent: 'space-between' }}>
              <span style={{ fontFamily: 'var(--font-mono)', fontSize: '0.72rem', color: 'var(--text-muted)' }}>
                SYNCED TO UNITY WEBGL &amp; GLOBAL LEADERBOARDS
              </span>
              <a href="#deploy" className="tac-btn primary sm">
                READY FOR DEPLOYMENT
              </a>
            </div>
          </div>
        </section>

        {/* 1. FULLSCREEN UNITY WEBGL GAME LAUNCHER */}
        <section id="deploy" className="tac-panel">
          <div className="section-header">
            <div>
              <div className="section-kicker">// DIRECT BROWSER DEPLOYMENT · /GAME/</div>
              <h2 className="section-title">Unity 6 WebGL Tactical Launcher</h2>
            </div>
            <div className="btn-row">
              <button type="button" className="tac-btn sm" onClick={() => setIframeNonce((n) => n + 1)}>
                ↻ Reload Sim
              </button>
              {gameBuildAvailable && (
                <a
                  href={gameIframeSrc}
                  target="_blank"
                  rel="noopener noreferrer"
                  className="tac-btn sm"
                >
                  ↗ Direct /game/ Tab
                </a>
              )}
              <button type="button" className="tac-btn primary sm" onClick={handleFullscreen}>
                ⛶ Fullscreen Combat
              </button>
            </div>
          </div>

          <div className="launcher-toolbar">
            <div className="launcher-controls-left">
              <div className="field-group" style={{ minWidth: '200px' }}>
                <label className="field-label" htmlFor="mode-select">Operation Mode</label>
                <select
                  id="mode-select"
                  className="tac-select"
                  value={launchMode}
                  onChange={(e) => setLaunchMode(e.target.value)}
                >
                  {GAME_MODES.map((m) => (
                    <option key={m.id} value={m.id}>
                      {m.label.toUpperCase()}
                    </option>
                  ))}
                </select>
              </div>

              <div className="field-group" style={{ width: '175px' }}>
                <label className="field-label" htmlFor="room-input">6-Char Room (Optional)</label>
                <input
                  id="room-input"
                  className="tac-input"
                  maxLength={6}
                  value={roomCodeInput}
                  onChange={(e) => setRoomCodeInput(e.target.value.replace(/[^a-zA-Z0-9]/g, '').toUpperCase())}
                  placeholder="SOLO / BOTS"
                />
              </div>

              <button
                type="button"
                className="tac-btn cyan"
                onClick={handleCreateRoom}
                disabled={creatingRoom}
              >
                {creatingRoom ? 'GENERATING...' : '+ Create 6-Char Room'}
              </button>
            </div>

            <div className="btn-row">
              <button type="button" className="tac-btn primary" onClick={handleDeploy}>
                ▶ DEPLOY TO OUTPOST VANGUARD
              </button>
            </div>
          </div>

          {roomStatusMsg && (
            <div
              style={{
                marginBottom: '0.85rem',
                padding: '0.55rem 0.9rem',
                background: 'rgba(34, 211, 238, 0.1)',
                border: '1px solid rgba(34, 211, 238, 0.4)',
                fontFamily: 'var(--font-mono)',
                fontSize: '0.78rem',
                color: 'var(--cyan)'
              }}
            >
              {roomStatusMsg}
            </div>
          )}

          <div
            ref={stageRef}
            className="webgl-stage"
            onClick={() => iframeRef.current?.focus()}
          >
            {isDeployed && gameBuildAvailable ? (
              <iframe
                ref={iframeRef}
                key={iframeNonce}
                src={gameIframeSrc}
                title="STRIKEZONE: OPS Unity WebGL"
                className="webgl-iframe"
                allow="fullscreen; autoplay; pointer-lock; gamepad; clipboard-read; clipboard-write"
                allowFullScreen
              />
            ) : (
              <div className="webgl-overlay">
                <div className="radar-ring">
                  <div className="radar-core" />
                </div>

                {gameBuildAvailable ? (
                  <>
                    <div className="overlay-title">
                      OUTPOST VANGUARD READY — [{clanTag || 'OPS'}] {callsign || 'GHOST-01'}
                    </div>
                    <p className="overlay-sub">
                      WebGL combat build verified at <code>/game/</code>. Click below to initialize
                      the Unity 6 URP tactical engine with pointer-lock mouse aim and live Supabase
                      telemetry.
                    </p>
                    <div className="btn-row">
                      <button type="button" className="tac-btn primary" onClick={handleDeploy}>
                        ▶ LAUNCH WEBGL OPERATION
                      </button>
                      <button type="button" className="tac-btn" onClick={handleFullscreen}>
                        ⛶ Enter Fullscreen Mode
                      </button>
                    </div>
                  </>
                ) : (
                  <>
                    <div className="overlay-title">
                      {checkingBuild
                        ? 'SCANNING /GAME/ WEBGL ARTIFACTS...'
                        : 'STANDBY // WEBGL BUILD STAGING AT /GAME/'}
                    </div>
                    <p className="overlay-sub">
                      Supabase Backend, Realtime 6-character rooms, and Global Leaderboards are
                      LIVE. Once the Unity 6 WebGL build finishes exporting to{' '}
                      <code>public/game/</code>, click Re-Check or Deploy to launch immediately.
                    </p>
                    <div className="btn-row">
                      <button type="button" className="tac-btn primary" onClick={probeWebGlBuild}>
                        ↻ Re-Check /game/ Build Status
                      </button>
                    </div>
                  </>
                )}
              </div>
            )}
          </div>

          <div className="launcher-footer-bar">
            <span>
              CLICK INSIDE VIEWPORT TO LOCK CURSOR · PRESS [V] IN-GAME FOR 1ST/3RD-PERSON TOGGLE · [ESC] TO RELEASE CURSOR
            </span>
            <span>
              TARGET: {roomCodeInput.length === 6 ? `ROOM ${roomCodeInput} (+ BOT FILL)` : 'DROP-IN TACTICAL AI BOTS'}
            </span>
          </div>
        </section>

        {/* 2. LIVE 6-CHARACTER MULTIPLAYER ROOMS */}
        <section id="rooms" className="tac-panel">
          <div className="section-header">
            <div>
              <div className="section-kicker">// SUPABASE REALTIME BROADCAST · DROP-IN BOTS + PLAYERS</div>
              <h2 className="section-title">Active 6-Character Tactical Rooms</h2>
            </div>
            <div className="btn-row">
              <button type="button" className="tac-btn cyan sm" onClick={handleCreateRoom} disabled={creatingRoom}>
                + Host New 6-Char Room
              </button>
              <button type="button" className="tac-btn sm" onClick={loadRooms}>
                ↻ Refresh Rooms
              </button>
            </div>
          </div>

          {rooms.length === 0 ? (
            <div
              style={{
                padding: '1.35rem',
                border: '1px dashed var(--border-dim)',
                textAlign: 'center',
                color: 'var(--text-muted)',
                fontFamily: 'var(--font-mono)',
                fontSize: '0.82rem'
              }}
            >
              NO PUBLIC ROOMS CURRENTLY OPEN — CLICK &quot;+ HOST NEW 6-CHAR ROOM&quot; TO GENERATE AN INSTANT SQUAD CODE WITH AI BOT FILL.
            </div>
          ) : (
            <div className="rooms-grid">
              {rooms.map((room) => (
                <div key={room.room_code} className="room-card">
                  <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                    <span className="room-code-badge">{room.room_code}</span>
                    <span className="spec-tag highlight">{room.game_mode.toUpperCase()}</span>
                  </div>
                  <div className="room-meta">
                    <span>HOST: {room.host_callsign}</span>
                    <span>
                      {room.player_count}/{room.max_players} OPS {room.bot_fill ? '(+BOTS)' : ''}
                    </span>
                  </div>
                  <div className="room-meta">
                    <span>MAP: {room.map_name}</span>
                    <button
                      type="button"
                      className="tac-btn primary sm"
                      onClick={() => handleJoinListedRoom(room)}
                    >
                      Join Room →
                    </button>
                  </div>
                </div>
              ))}
            </div>
          )}
        </section>

        {/* 3. LIVE SUPABASE GLOBAL LEADERBOARDS */}
        <section id="leaderboards" className="tac-panel">
          <div className="section-header">
            <div>
              <div className="section-kicker">// LIVE POSTGRES + REALTIME STREAM</div>
              <h2 className="section-title">Global Vanguard Leaderboards</h2>
            </div>

            <div className="mode-tabs">
              {GAME_MODES.map((m) => (
                <button
                  key={m.id}
                  type="button"
                  className={`mode-tab ${activeLbMode === m.id ? 'active' : ''}`}
                  onClick={() => setActiveLbMode(m.id)}
                >
                  {m.short}
                </button>
              ))}
            </div>
          </div>

          <div className="table-wrap">
            <table className="lb-table">
              <thead>
                <tr>
                  <th>Rank</th>
                  <th>Operator Callsign</th>
                  {activeLbMode === 'zombies' && <th>Max Wave</th>}
                  {activeLbMode === 'ctf' && <th>Flag Captures</th>}
                  <th>Kills</th>
                  <th>Deaths</th>
                  <th>K/D</th>
                  <th>Combat Score</th>
                  <th>Primary Weapon</th>
                  <th>Outcome</th>
                </tr>
              </thead>
              <tbody>
                {loadingLb ? (
                  <tr>
                    <td colSpan={9} style={{ textAlign: 'center', padding: '2rem', fontFamily: 'var(--font-mono)', color: 'var(--text-muted)' }}>
                      RETRIEVING VERIFIED COMBAT RECORDS FROM SUPABASE...
                    </td>
                  </tr>
                ) : leaderboard.length === 0 ? (
                  <tr>
                    <td colSpan={9} style={{ textAlign: 'center', padding: '2rem', fontFamily: 'var(--font-mono)', color: 'var(--text-muted)' }}>
                      NO RECORDS LOGGED FOR THIS OPERATION YET. DEPLOY ABOVE TO CLAIM RANK #01.
                    </td>
                  </tr>
                ) : (
                  leaderboard.map((entry, idx) => {
                    const rank = idx + 1;
                    const kd = entry.deaths > 0 ? (entry.kills / entry.deaths).toFixed(2) : entry.kills.toFixed(2);
                    return (
                      <tr key={entry.id}>
                        <td className={`rank-cell ${rank <= 3 ? `rank-${rank}` : ''}`}>
                          #{String(rank).padStart(2, '0')}
                        </td>
                        <td>
                          <span className="clan-chip">[{entry.clan_tag || 'OPS'}]</span>
                          <span className="callsign-name">{entry.callsign}</span>
                        </td>
                        {activeLbMode === 'zombies' && (
                          <td className="stat-highlight">WAVE {entry.max_wave}</td>
                        )}
                        {activeLbMode === 'ctf' && (
                          <td className="stat-highlight">{entry.captures} CAPS</td>
                        )}
                        <td className={activeLbMode === 'tdm' || activeLbMode === 'ffa' ? 'stat-highlight' : 'mono-val'}>
                          {entry.kills}
                        </td>
                        <td className="mono-val">{entry.deaths}</td>
                        <td className="mono-val">{kd}</td>
                        <td className="mono-val">{Number(entry.score || 0).toLocaleString()}</td>
                        <td className="mono-val" style={{ color: 'var(--text-muted)' }}>
                          {entry.weapon_used || 'M4A1 Tactical'}
                        </td>
                        <td>
                          {activeLbMode === 'zombies' ? (
                            <span className="win-badge">EXTRACTED</span>
                          ) : entry.won ? (
                            <span className="win-badge">VICTORY</span>
                          ) : (
                            <span className="mono-val" style={{ color: 'var(--text-dim)', fontSize: '0.72rem' }}>
                              COMBATANT
                            </span>
                          )}
                        </td>
                      </tr>
                    );
                  })
                )}
              </tbody>
            </table>
          </div>
        </section>

        {/* 4. LIVE ARSENAL TELEMETRY (FROM SUPABASE GAME_CONFIG) */}
        <section id="arsenal" className="tac-panel">
          <div className="section-header">
            <div>
              <div className="section-kicker">// LIVE BALANCE TELEMETRY · PUBLIC.GAME_CONFIG</div>
              <h2 className="section-title">Tactical Loadout Arsenal (6 Weapons)</h2>
            </div>
            <span className="spec-tag">LIVE SUPABASE CONFIG</span>
          </div>

          <div className="arsenal-grid">
            {weapons.map((w) => {
              const p = w.payload || {};
              const dmg = p.damage || (p.damage_per_pellet ? p.damage_per_pellet * (p.pellets || 8) : p.max_damage || 50);
              const rpm = p.fire_rate_rpm || 60;
              const dmgPct = Math.min(100, Math.round((dmg / 185) * 100));
              const rpmPct = Math.min(100, Math.round((rpm / 900) * 100));

              return (
                <div key={w.key} className="weapon-card">
                  <div className="weapon-header">
                    <div className="weapon-name">{w.display_name}</div>
                    <div className="weapon-class">{w.role}</div>
                  </div>

                  {WEAPON_ICONS[w.key] && (
                    <div className="weapon-silhouette-wrap">
                      <img
                        src={WEAPON_ICONS[w.key]}
                        alt={w.display_name}
                        className="weapon-silhouette-img"
                      />
                    </div>
                  )}

                  <div className="stat-bar-row">
                    <div className="stat-bar-label">
                      <span>LETHALITY / DAMAGE</span>
                      <span>
                        {p.damage_per_pellet
                          ? `${p.damage_per_pellet} x ${p.pellets} PELLETS`
                          : `${dmg} DMG`}
                      </span>
                    </div>
                    <div className="stat-bar-track">
                      <div className="stat-bar-fill" style={{ width: `${dmgPct}%` }} />
                    </div>
                  </div>

                  {p.fire_rate_rpm ? (
                    <div className="stat-bar-row">
                      <div className="stat-bar-label">
                        <span>CYCLIC FIRE RATE</span>
                        <span>{p.fire_rate_rpm} RPM</span>
                      </div>
                      <div className="stat-bar-track">
                        <div className="stat-bar-fill" style={{ width: `${rpmPct}%` }} />
                      </div>
                    </div>
                  ) : (
                    <div className="stat-bar-row">
                      <div className="stat-bar-label">
                        <span>BLAST RADIUS / FUSE</span>
                        <span>{p.blast_radius_m}m · {p.fuse_seconds}s</span>
                      </div>
                      <div className="stat-bar-track">
                        <div className="stat-bar-fill" style={{ width: '82%' }} />
                      </div>
                    </div>
                  )}

                  <div className="room-meta" style={{ marginTop: 'auto', paddingTop: '0.35rem' }}>
                    <span>
                      {p.mag_size
                        ? `MAG: ${p.mag_size} / ${p.reserve_ammo}`
                        : `CARRY: ${p.max_carry || 4} FRAGS`}
                    </span>
                    <span>
                      {p.wall_buy_cost ? `WALL-BUY: ${p.wall_buy_cost} PTS` : 'G KEY LETHAL'}
                    </span>
                  </div>
                </div>
              );
            })}
          </div>
        </section>

        {/* 5. 4 GAME MODES & TACTICAL CONTROLS GUIDE */}
        <section id="intel" className="tac-panel">
          <div className="section-header">
            <div>
              <div className="section-kicker">// FIELD MANUAL · OUTPOST VANGUARD</div>
              <h2 className="section-title">4 Combat Modes &amp; Tactical Controls</h2>
            </div>
          </div>

          <div className="modes-grid" style={{ marginBottom: '1.75rem' }}>
            {GAME_MODES.map((m) => (
              <div key={m.id} className="mode-card">
                <div className="mode-num">{m.code}</div>
                <h3>{m.label}</h3>
                <p>{m.summary}</p>
                <div className="mode-rule-pill">{m.winRule}</div>
              </div>
            ))}
          </div>

          <div className="section-kicker" style={{ marginBottom: '0.75rem' }}>
            // KEYBOARD &amp; MOUSE COMBAT BINDINGS
          </div>
          <div className="controls-grid">
            {CONTROLS.map((c) => (
              <div key={c.key} className="keybind-item">
                <span className="key-cap">{c.key}</span>
                <span className="key-desc">{c.action}</span>
              </div>
            ))}
          </div>
        </section>
      </main>

      <footer className="portal-footer">
        STRIKEZONE: OPS // UNITY 6 URP WEBGL + SUPABASE REALTIME MULTIPLAYER // OUTPOST VANGUARD
      </footer>
    </>
  );
}
