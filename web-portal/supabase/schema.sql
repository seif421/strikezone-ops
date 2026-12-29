-- STRIKEZONE: OPS — Supabase Postgres Schema, RLS Policies, Realtime & Live Balance Config
-- Project: strikezone-ops (gwrnflleassmpcigtlyo)

create extension if not exists pgcrypto;

-- 1. PLAYERS TABLE (Callsigns & Career Stats)
create table if not exists public.players (
    id uuid primary key default gen_random_uuid(),
    device_id text unique not null check (char_length(device_id) between 6 and 128),
    callsign text not null check (char_length(trim(callsign)) between 2 and 24),
    clan_tag text not null default 'OPS' check (char_length(clan_tag) between 0 and 6),
    total_kills integer not null default 0 check (total_kills >= 0),
    total_deaths integer not null default 0 check (total_deaths >= 0),
    total_wins integer not null default 0 check (total_wins >= 0),
    total_captures integer not null default 0 check (total_captures >= 0),
    max_zombies_wave integer not null default 0 check (max_zombies_wave >= 0),
    matches_played integer not null default 0 check (matches_played >= 0),
    created_at timestamptz not null default now(),
    last_seen_at timestamptz not null default now()
);

create index if not exists idx_players_callsign on public.players (callsign);
create index if not exists idx_players_max_wave on public.players (max_zombies_wave desc);
create index if not exists idx_players_total_kills on public.players (total_kills desc);

-- 2. LEADERBOARD ENTRIES TABLE (Zombies Max Wave, TDM, FFA, CTF Kills/Captures/Wins)
create table if not exists public.leaderboard_entries (
    id uuid primary key default gen_random_uuid(),
    player_id uuid references public.players(id) on delete set null,
    callsign text not null check (char_length(trim(callsign)) between 2 and 24),
    clan_tag text not null default 'OPS' check (char_length(clan_tag) between 0 and 6),
    game_mode text not null check (game_mode in ('zombies', 'tdm', 'ffa', 'ctf')),
    score integer not null default 0 check (score >= 0 and score <= 10000000),
    max_wave integer not null default 0 check (max_wave >= 0 and max_wave <= 999),
    kills integer not null default 0 check (kills >= 0 and kills <= 10000),
    deaths integer not null default 0 check (deaths >= 0 and deaths <= 10000),
    captures integer not null default 0 check (captures >= 0 and captures <= 100),
    won boolean not null default false,
    weapon_used text not null default 'M4A1 Tactical' check (char_length(weapon_used) <= 48),
    room_code text check (room_code is null or room_code ~ '^[A-Z0-9]{6}$'),
    duration_seconds integer not null default 0 check (duration_seconds >= 0 and duration_seconds <= 86400),
    created_at timestamptz not null default now()
);

create index if not exists idx_leaderboard_zombies on public.leaderboard_entries (game_mode, max_wave desc, kills desc, score desc);
create index if not exists idx_leaderboard_kills on public.leaderboard_entries (game_mode, kills desc, score desc);
create index if not exists idx_leaderboard_ctf on public.leaderboard_entries (game_mode, captures desc, kills desc, score desc);
create index if not exists idx_leaderboard_created_at on public.leaderboard_entries (created_at desc);

-- 3. GAME CONFIG TABLE (Live Weapon Balance, Zombies Scaling & Mode Rules)
create table if not exists public.game_config (
    key text primary key,
    category text not null check (category in ('weapon', 'zombies', 'mode', 'network')),
    display_name text not null,
    payload jsonb not null,
    updated_at timestamptz not null default now()
);

-- 4. MULTIPLAYER ROOMS TABLE (6-Char Room Registry for Drop-in Bots + Real Players)
-- Realtime sync happens over Supabase Realtime Broadcast topic: "room:<ROOM_CODE>"
create table if not exists public.multiplayer_rooms (
    room_code char(6) primary key check (room_code ~ '^[A-Z0-9]{6}$'),
    host_callsign text not null check (char_length(trim(host_callsign)) between 2 and 24),
    game_mode text not null check (game_mode in ('zombies', 'tdm', 'ffa', 'ctf')),
    map_name text not null default 'Outpost Vanguard',
    player_count integer not null default 1 check (player_count >= 0 and player_count <= 16),
    max_players integer not null default 8 check (max_players between 2 and 16),
    bot_fill boolean not null default true,
    status text not null default 'open' check (status in ('open', 'in_progress', 'closed')),
    created_at timestamptz not null default now(),
    updated_at timestamptz not null default now()
);

create index if not exists idx_rooms_active on public.multiplayer_rooms (status, updated_at desc);

-- 5. RPC HELPERS FOR CLEAN ATOMIC SCORE SUBMISSION & PROFILE UPSERT
create or replace function public.submit_leaderboard_score(
    p_device_id text,
    p_callsign text,
    p_clan_tag text default 'OPS',
    p_game_mode text default 'tdm',
    p_score integer default 0,
    p_max_wave integer default 0,
    p_kills integer default 0,
    p_deaths integer default 0,
    p_captures integer default 0,
    p_won boolean default false,
    p_weapon_used text default 'M4A1 Tactical',
    p_room_code text default null,
    p_duration_seconds integer default 0
)
returns uuid
language plpgsql
security invoker
set search_path = public
as $$
declare
    v_player_id uuid;
    v_entry_id uuid;
    v_clean_callsign text := upper(substring(trim(coalesce(nullif(trim(p_callsign), ''), 'OPERATOR')) from 1 for 24));
    v_clean_clan text := upper(substring(trim(coalesce(p_clan_tag, 'OPS')) from 1 for 6));
    v_clean_room text := case when p_room_code ~ '^[A-Z0-9]{6}$' then p_room_code else null end;
begin
    insert into public.players (
        device_id, callsign, clan_tag,
        total_kills, total_deaths, total_wins, total_captures,
        max_zombies_wave, matches_played, last_seen_at
    )
    values (
        p_device_id, v_clean_callsign, v_clean_clan,
        greatest(p_kills, 0), greatest(p_deaths, 0), case when p_won then 1 else 0 end, greatest(p_captures, 0),
        case when p_game_mode = 'zombies' then greatest(p_max_wave, 0) else 0 end, 1, now()
    )
    on conflict (device_id) do update set
        callsign = excluded.callsign,
        clan_tag = excluded.clan_tag,
        total_kills = public.players.total_kills + excluded.total_kills,
        total_deaths = public.players.total_deaths + excluded.total_deaths,
        total_wins = public.players.total_wins + excluded.total_wins,
        total_captures = public.players.total_captures + excluded.total_captures,
        max_zombies_wave = greatest(public.players.max_zombies_wave, excluded.max_zombies_wave),
        matches_played = public.players.matches_played + 1,
        last_seen_at = now()
    returning id into v_player_id;

    insert into public.leaderboard_entries (
        player_id, callsign, clan_tag, game_mode,
        score, max_wave, kills, deaths, captures, won,
        weapon_used, room_code, duration_seconds
    )
    values (
        v_player_id, v_clean_callsign, v_clean_clan, p_game_mode,
        greatest(p_score, 0), greatest(p_max_wave, 0), greatest(p_kills, 0),
        greatest(p_deaths, 0), greatest(p_captures, 0), coalesce(p_won, false),
        coalesce(nullif(trim(p_weapon_used), ''), 'M4A1 Tactical'),
        v_clean_room, greatest(p_duration_seconds, 0)
    )
    returning id into v_entry_id;

    return v_entry_id;
end;
$$;

grant execute on function public.submit_leaderboard_score(text, text, text, text, integer, integer, integer, integer, integer, boolean, text, text, integer) to anon, authenticated;

-- 6. ROW LEVEL SECURITY (RLS) POLICIES
alter table public.players enable row level security;
alter table public.leaderboard_entries enable row level security;
alter table public.game_config enable row level security;
alter table public.multiplayer_rooms enable row level security;

-- Drop policies if re-running idempotently
drop policy if exists "players_select_public" on public.players;
drop policy if exists "players_insert_public" on public.players;
drop policy if exists "players_update_public" on public.players;

create policy "players_select_public" on public.players
    for select to anon, authenticated using (true);

create policy "players_insert_public" on public.players
    for insert to anon, authenticated
    with check (char_length(trim(callsign)) between 2 and 24 and char_length(device_id) between 6 and 128);

create policy "players_update_public" on public.players
    for update to anon, authenticated
    using (true)
    with check (char_length(trim(callsign)) between 2 and 24);

drop policy if exists "leaderboard_select_public" on public.leaderboard_entries;
drop policy if exists "leaderboard_insert_public" on public.leaderboard_entries;

create policy "leaderboard_select_public" on public.leaderboard_entries
    for select to anon, authenticated using (true);

create policy "leaderboard_insert_public" on public.leaderboard_entries
    for insert to anon, authenticated
    with check (
        game_mode in ('zombies', 'tdm', 'ffa', 'ctf')
        and char_length(trim(callsign)) between 2 and 24
        and score >= 0 and score <= 10000000
        and kills >= 0 and kills <= 10000
        and max_wave >= 0 and max_wave <= 999
        and captures >= 0 and captures <= 100
    );

drop policy if exists "game_config_select_public" on public.game_config;
create policy "game_config_select_public" on public.game_config
    for select to anon, authenticated using (true);

drop policy if exists "rooms_select_public" on public.multiplayer_rooms;
drop policy if exists "rooms_insert_public" on public.multiplayer_rooms;
drop policy if exists "rooms_update_public" on public.multiplayer_rooms;

create policy "rooms_select_public" on public.multiplayer_rooms
    for select to anon, authenticated using (true);

create policy "rooms_insert_public" on public.multiplayer_rooms
    for insert to anon, authenticated
    with check (room_code ~ '^[A-Z0-9]{6}$' and game_mode in ('zombies', 'tdm', 'ffa', 'ctf'));

create policy "rooms_update_public" on public.multiplayer_rooms
    for update to anon, authenticated
    using (true)
    with check (room_code ~ '^[A-Z0-9]{6}$' and player_count between 0 and 16);

-- 7. ENABLE REALTIME POSTGRES CHANGES ON LEADERBOARDS & MULTIPLAYER ROOMS
do $$
begin
    if not exists (
        select 1 from pg_publication_tables
        where pubname = 'supabase_realtime' and schemaname = 'public' and tablename = 'leaderboard_entries'
    ) then
        alter publication supabase_realtime add table public.leaderboard_entries;
    end if;

    if not exists (
        select 1 from pg_publication_tables
        where pubname = 'supabase_realtime' and schemaname = 'public' and tablename = 'multiplayer_rooms'
    ) then
        alter publication supabase_realtime add table public.multiplayer_rooms;
    end if;
end
$$;

-- 8. SEED LIVE GAME BALANCE CONFIG (6 Weapons + Zombies + 4 Modes + Network Tick)
insert into public.game_config (key, category, display_name, payload)
values
    ('weapon_m4a1', 'weapon', 'M4A1 Tactical', '{"damage": 32, "headshot_multiplier": 1.6, "fire_rate_rpm": 750, "mag_size": 30, "reserve_ammo": 180, "reload_sec": 2.1, "ads_fov": 45, "spread_hip": 1.8, "spread_ads": 0.25, "wall_buy_cost": 1200}'::jsonb),
    ('weapon_mp5sd', 'weapon', 'MP5-SD', '{"damage": 25, "headshot_multiplier": 1.45, "fire_rate_rpm": 880, "mag_size": 32, "reserve_ammo": 192, "reload_sec": 1.85, "ads_fov": 50, "spread_hip": 1.2, "spread_ads": 0.35, "wall_buy_cost": 1000}'::jsonb),
    ('weapon_m870', 'weapon', 'M870 Breacher', '{"damage_per_pellet": 18, "pellets": 8, "headshot_multiplier": 1.35, "fire_rate_rpm": 78, "mag_size": 8, "reserve_ammo": 48, "reload_sec": 0.55, "ads_fov": 52, "spread_hip": 5.2, "spread_ads": 3.4, "wall_buy_cost": 1500}'::jsonb),
    ('weapon_m24', 'weapon', 'M24 Marksman', '{"damage": 98, "headshot_multiplier": 2.5, "fire_rate_rpm": 48, "mag_size": 5, "reserve_ammo": 35, "reload_sec": 2.7, "ads_fov": 18, "scope_overlay": true, "spread_hip": 6.5, "spread_ads": 0.02, "wall_buy_cost": 2000}'::jsonb),
    ('weapon_m1911', 'weapon', 'M1911 Tactical', '{"damage": 36, "headshot_multiplier": 1.75, "fire_rate_rpm": 420, "mag_size": 8, "reserve_ammo": 64, "reload_sec": 1.45, "ads_fov": 54, "spread_hip": 1.4, "spread_ads": 0.3, "wall_buy_cost": 500}'::jsonb),
    ('weapon_m67_frag', 'weapon', 'M67 Frag Grenade', '{"max_damage": 185, "blast_radius_m": 6.5, "fuse_seconds": 3.5, "throw_force": 19.5, "starting_count": 2, "max_carry": 4}'::jsonb),
    ('zombies_balance', 'zombies', 'Zombies Wave & Economy Config', '{"starting_points": 500, "points_per_hit": 10, "points_per_kill": 100, "points_per_headshot": 150, "mystery_box_cost": 950, "pack_a_punch_cost": 5000, "pap_damage_multiplier": 2.2, "pap_mag_multiplier": 1.5, "base_zombies_wave_1": 6, "zombies_per_wave_add": 4, "base_hp": 100, "hp_growth_per_wave": 35, "powerup_drop_chance": 0.14, "double_points_duration": 30, "insta_kill_duration": 30}'::jsonb),
    ('modes_rules', 'mode', 'Core Tactical Modes Rules', '{"tdm_kill_limit": 50, "tdm_team_size": 5, "ffa_kill_limit": 25, "ffa_combatants": 8, "ctf_capture_limit": 3, "ctf_return_time_sec": 15, "respawn_delay_sec": 3.0, "bot_fill_enabled": true}'::jsonb),
    ('realtime_network', 'network', 'Realtime Room Sync Schema', '{"room_code_length": 6, "channel_prefix": "room:", "transform_send_hz": 15, "heartbeat_interval_sec": 20, "max_room_players": 8, "events": ["player_join", "player_leave", "player_state", "player_shoot", "player_hit", "grenade_throw", "score_sync", "mode_event"]}'::jsonb)
on conflict (key) do update set
    payload = excluded.payload,
    display_name = excluded.display_name,
    updated_at = now();

-- 9. SEED INITIAL VANGUARD DIVISION GLOBAL LEADERBOARD RECORDS
do $$
begin
    if not exists (select 1 from public.leaderboard_entries limit 1) then
        perform public.submit_leaderboard_score('seed-ops-ghost-01', 'GHOST-ACTUAL', 'TF141', 'zombies', 148500, 34, 812, 2, 0, true, 'M4A1 Tactical (PaP)', 'ZMB901', 2640);
        perform public.submit_leaderboard_score('seed-ops-viper-02', 'VIPER-06', 'VNGD', 'zombies', 119200, 28, 654, 3, 0, true, 'M870 Breacher (PaP)', 'ZMB901', 2190);
        perform public.submit_leaderboard_score('seed-ops-reaper-03', 'REAPER-X', 'APEX', 'zombies', 96400, 23, 510, 4, 0, false, 'MP5-SD (PaP)', 'ZMB404', 1820);
        perform public.submit_leaderboard_score('seed-ops-valkyrie-04', 'VALKYRIE', 'RAID', 'zombies', 78300, 19, 398, 2, 0, false, 'M24 Marksman', 'ZMB212', 1490);

        perform public.submit_leaderboard_score('seed-ops-kilo-05', 'KILO-NINE', 'OPS', 'tdm', 6450, 0, 42, 9, 0, true, 'M4A1 Tactical', 'TDM774', 540);
        perform public.submit_leaderboard_score('seed-ops-shadow-06', 'SHADOW-7', 'TF141', 'tdm', 5820, 0, 37, 11, 0, true, 'MP5-SD', 'TDM774', 540);
        perform public.submit_leaderboard_score('seed-ops-nomad-07', 'NOMAD-OPS', 'VNGD', 'tdm', 5190, 0, 33, 14, 0, false, 'M24 Marksman', 'TDM318', 510);

        perform public.submit_leaderboard_score('seed-ops-apex-08', 'APEX-ZERO', 'APEX', 'ffa', 4250, 0, 25, 6, 0, true, 'MP5-SD', 'FFA880', 390);
        perform public.submit_leaderboard_score('seed-ops-specter-09', 'SPECTER-1', 'RAID', 'ffa', 3910, 0, 23, 10, 0, false, 'M870 Breacher', 'FFA880', 390);
        perform public.submit_leaderboard_score('seed-ops-frost-10', 'FROST-ACTUAL', 'OPS', 'ffa', 3540, 0, 21, 12, 0, false, 'M4A1 Tactical', 'FFA119', 410);

        perform public.submit_leaderboard_score('seed-ops-titan-11', 'TITAN-04', 'VNGD', 'ctf', 5900, 0, 29, 8, 3, true, 'MP5-SD', 'CTF550', 480);
        perform public.submit_leaderboard_score('seed-ops-raven-12', 'RAVEN-SIX', 'TF141', 'ctf', 5240, 0, 26, 9, 2, true, 'M4A1 Tactical', 'CTF550', 480);
        perform public.submit_leaderboard_score('seed-ops-warden-13', 'WARDEN', 'OPS', 'ctf', 4600, 0, 24, 11, 2, false, 'M870 Breacher', 'CTF209', 505);
    end if;
end
$$;
