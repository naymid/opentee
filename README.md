# OpenTee

A free, open-source golf simulator for Windows. It reads shots from home launch monitors
(Garmin R10 and Square Golf first, plus anything that speaks the GSPro Open Connect API),
flies them with validated ball physics, and plays them on a driving range and on courses
rebuilt from public survey data.

Status: early development. Phase 1 (ball physics) is done.

## Ball physics

`src/OpenTee.Physics` is a standalone C# library (no engine dependency):

- Flight: drag and lift from Reynolds number and spin ratio, spin decay, air density from
  temperature, altitude and humidity, and a height-dependent wind profile. RK4 at 1 ms.
- Ground: Penner-style bounce (speed-dependent restitution, landing crater, spin-dependent
  friction), skid-then-roll with check and spin-back, per-surface properties, course firmness,
  and Stimpmeter-based green speed with slope break.
- A full driver shot (flight, bounces, roll) computes in about 6 ms.

The aerodynamic constants are fitted to TrackMan tour averages with `tools/calibrate`:

| Verified row | Carry vs TrackMan | Apex vs TrackMan |
|---|---|---|
| PGA driver | −1.8% | −1.0% |
| PGA 6-iron | −0.1% | +2.9% |
| PGA 7-iron | −1.9% | −2.0% |
| LPGA driver | +1.5% | +2.7% |

The other 19 tour rows are within ±3.7% on carry. A tour driver gains 5.9% carry in Denver.

```
dotnet test tests/OpenTee.Physics.Tests
dotnet run --project tools/calibrate -c Release -- --report-only   # per-club table
dotnet run --project tools/calibrate -c Release -- --ground        # bounce/roll diagnostics
```

## License

Code: MIT. Course data derived from OpenStreetMap will ship under ODbL in `courses/`.
Not affiliated with any golf course, launch monitor maker or simulator company.
