import { createClient } from '@supabase/supabase-js';

export const SUPABASE_URL =
  process.env.NEXT_PUBLIC_SUPABASE_URL || 'https://gwrnflleassmpcigtlyo.supabase.co';

export const SUPABASE_ANON_KEY =
  process.env.NEXT_PUBLIC_SUPABASE_ANON_KEY ||
  'eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6Imd3cm5mbGxlYXNzbXBjaWd0bHlvIiwicm9sZSI6ImFub24iLCJpYXQiOjE3OTg1NjI5OTQsImV4cCI6MjExNDEzODk5NH0.Gd6MYxqXnUg2ujdI70zUHUbqT1bCeT3ioCuVusk08-I';

export const supabase = createClient(SUPABASE_URL, SUPABASE_ANON_KEY, {
  realtime: {
    params: {
      eventsPerSecond: 20
    }
  }
});

export function generateRoomCode() {
  const alphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789';
  let code = '';
  for (let i = 0; i < 6; i++) {
    code += alphabet[Math.floor(Math.random() * alphabet.length)];
  }
  return code;
}

export async function fetchModeLeaderboard(mode, limit = 15) {
  let query = supabase
    .from('leaderboard_entries')
    .select('id, callsign, clan_tag, game_mode, score, max_wave, kills, deaths, captures, won, weapon_used, room_code, created_at')
    .eq('game_mode', mode);

  if (mode === 'zombies') {
    query = query.order('max_wave', { ascending: false }).order('kills', { ascending: false }).order('score', { ascending: false });
  } else if (mode === 'ctf') {
    query = query.order('captures', { ascending: false }).order('kills', { ascending: false }).order('score', { ascending: false });
  } else {
    query = query.order('kills', { ascending: false }).order('score', { ascending: false });
  }

  const { data, error } = await query.limit(limit);
  if (error) {
    console.warn('Leaderboard query warning:', error.message);
    return [];
  }
  return data || [];
}

export async function fetchWeaponConfigs() {
  const { data, error } = await supabase
    .from('game_config')
    .select('key, category, display_name, payload, updated_at')
    .eq('category', 'weapon');

  if (error) {
    console.warn('Config query warning:', error.message);
    return [];
  }
  return data || [];
}

export async function fetchActiveRooms() {
  const { data, error } = await supabase
    .from('multiplayer_rooms')
    .select('room_code, host_callsign, game_mode, map_name, player_count, max_players, bot_fill, status, updated_at')
    .eq('status', 'open')
    .order('updated_at', { ascending: false })
    .limit(8);

  if (error) {
    return [];
  }
  return data || [];
}

export async function createMultiplayerRoom({ hostCallsign, gameMode }) {
  const roomCode = generateRoomCode();
  const maxPlayers = gameMode === 'tdm' ? 10 : gameMode === 'zombies' ? 4 : 8;

  const { error } = await supabase.from('multiplayer_rooms').upsert(
    {
      room_code: roomCode,
      host_callsign: (hostCallsign || 'OPERATOR').slice(0, 24).toUpperCase(),
      game_mode: gameMode,
      map_name: 'Outpost Vanguard',
      player_count: 1,
      max_players: maxPlayers,
      bot_fill: true,
      status: 'open'
    },
    { onConflict: 'room_code' }
  );

  if (error) {
    throw error;
  }
  return roomCode;
}
