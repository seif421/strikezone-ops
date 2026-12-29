import './globals.css';

export const metadata = {
  title: 'STRIKEZONE: OPS — Tactical Shooter & Global Command Portal',
  description:
    'Deploy into Outpost Vanguard in Unity 6 WebGL. 4 Tactical Game Modes (Zombies Wave Survival + Mystery Box + Pack-a-Punch, 5v5 TDM, FFA, CTF), 6-Char Online Multiplayer Rooms, and Live Global Leaderboards.'
};

export default function RootLayout({ children }) {
  return (
    <html lang="en">
      <head>
        <link rel="preconnect" href="https://fonts.googleapis.com" />
        <link rel="preconnect" href="https://fonts.gstatic.com" crossOrigin="anonymous" />
        <link
          href="https://fonts.googleapis.com/css2?family=Chakra+Petch:wght@500;600;700&family=JetBrains+Mono:wght@400;600;700&family=Rajdhani:wght@500;600;700&display=swap"
          rel="stylesheet"
        />
      </head>
      <body>{children}</body>
    </html>
  );
}
