# Charter

1. **How the original was learned.** By the project's own study of the
   original game: its data formats, measurements and recordings of the
   original running, and study of the original program itself (how it
   behaves, and reading its machine code where a measurement could not
   settle a rule). What was learned is written down as rules and
   specifications in the project's own words, and the code is written from
   them: no code is copied from the original program. Nothing is taken from
   leaked source, from other ports of the game or from the GPL LZO library.
   Third-party open-source code is used only under its own licence and is
   listed in `tools/release/THIRD-PARTY-NOTICES.txt`.
2. **No game files here.** Original executables, assets, extracted media and
   anything derived from them (goldens, traces, decode caches) are never
   committed. Godot's `res://` never holds game data; the install is read at
   runtime. A decode cache, if any, lives in `user://cache/`.
3. **Facts before names.** Fields whose meaning is not established keep
   their offset as their name (`Unk_0x38`). Open questions stay open (in the
   maintainers' own working notes, which are not part of this repository)
   rather than guessed at here.
4. **Faithful by default.** Behaviour matches the original game's. Each
   intentional difference sits behind an option and is listed in
   [docs/deviations.md](docs/deviations.md).
5. **Measured, not assumed.** Simulation code is accepted when it reproduces
   traces recorded from the real game, not when it looks right.
