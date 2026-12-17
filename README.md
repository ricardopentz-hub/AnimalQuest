# Animal Quest

Animal Quest is a Unity animal-collecting adventure prototype with local play, 24 themed levels, guest cloud profiles, and a real-time shared-player server. Six map-layout patterns, level-specific palettes, and animal coat/marking colors vary between stages. The game world and interface are generated from Unity primitives so the project runs without imported art.

## Run the Unity client

Open this folder in Unity 2022.3 LTS or newer and press **Play** in a scene. On desktop, use **WASD** or the **arrow keys** to move and **E** to meet a nearby animal. On iPad, use the lower-left virtual joystick and tap **Meet animal** when nearby. Pet, offer water, invite animals home, or leave using the on-screen encounter buttons. Multiplayer controls appear in the upper-right corner; enter the server URL, a display name, and a room code to join.

Single-player works without the server. Captured animals are saved locally; while online, the client also syncs the collection to the server.

## Run the server and MongoDB locally

Install Docker, then run from the repository root:

```sh
docker compose up --build
```

The API health check is at `http://localhost:5000/health`. Keep the Unity client pointed at `http://localhost:5000`; players on other devices should use the host machine's LAN address. On iPad/iOS, local plain-HTTP development may require a development-only App Transport Security exception in the exported Xcode project; use HTTPS/WSS for deployed servers and never ship a broad ATS exception. Use the same room code to meet in one room. Stop the local stack with `docker compose down`.

The ASP.NET Core server authenticates randomly issued guest tokens, saves player profiles in MongoDB, and relays server-validated movement snapshots over WebSockets. The MongoDB port is not published to the host. Configure `MONGODB_URI` and `MONGODB_DATABASE` on the server for another MongoDB deployment; never put the database connection string in the Unity client.

## Prototype limitations and production checklist

The current multiplayer slice synchronizes player avatars and cloud collection profiles; animal encounters are still resolved by each client. Guest tokens are stored in Unity `PlayerPrefs`, and the Docker stack uses an unauthenticated local MongoDB instance and plain HTTP. Before a public release, add secure platform credential storage, TLS/WSS, authenticated and authorized database access, server-authoritative encounter/progression rules, and backups/monitoring. The WebSocket client targets native Unity platforms, not WebGL.

## License

Animal Quest is proprietary software, copyright © 2026 Ricardo Pentz. Use, modification, distribution, and commercial use require a separate written license agreement. See [LICENSE](LICENSE).
