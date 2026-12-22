# Releasing No Hesi on itch.io

## 1. Make the zip

1. In Unity: **Edit > Project Settings > Player > Version**, set the version (starts at 0.1.0; raise it for every upload).
2. **No Hesi > Build > Windows zip for itch.io**. The first build takes a while.
3. The finished file is `Builds/NoHesi-Windows-<version>.zip`. Its folder opens by itself.
4. Test that file, not the editor: extract it on a different Windows PC if you can, play a run, buy something, close the
   game, start it again and check that the save is still there.

## 2. Create the page

On itch.io, sign in and choose **Dashboard > Create new project**.

| Field | Value |
|---|---|
| Title | No Hesi |
| Project URL | `no-hesi` if it is free |
| Short description | Weave a superbike through dense traffic, balance real physics wheelies and stay ahead of the police. |
| Classification | Games |
| Kind of project | Downloadable |
| Release status | In development |
| Pricing | No payments, or $0 or donate |
| Uploads | the zip, ticked as **Windows** |
| Genre | Racing |
| Tags | motorcycle, driving, physics, traffic, singleplayer, unity, controller |
| AI disclosure | The code was written with an AI assistant. Answer yes, for code. The models and sounds come from that code, not from recordings or an artist, so mention them if the form asks. |
| Visibility | **Draft** until the page is finished, then Restricted or Public |

## 3. Page text (copy and paste)

> **No hesitation.**
>
> Ride a high-powered sports bike through dense city traffic. Split lanes, lean through elevated curves, hold a wheelie
> at its balance point, and don't slow down: the police are always behind you.
>
> **The physics are the game**
> - Wheelies are simulated, not animated. Lean back, open the throttle, and keep the bike on its balance point. Go too
>   far and it throws you off.
> - Your lean is limited by what the tyres can hold, and rain takes grip away.
> - When you crash, bike and rider part ways and tumble by themselves.
>
> **What's in it**
> - Six motorcycles, from a friendly 400 to a 1400 cc hyperbike
> - Engine, ECU, suspension, brake, tyre and handling upgrades that change how the bike rides
> - Helmets, jackets and full outfits
> - Traffic that signals, merges, makes mistakes and moves over for sirens
> - Highways, city streets, bridges and tunnels, by day, by night and in the rain
> - Chase camera and helmet camera
>
> **This is an early version.** The visuals are simple shapes and the sounds are generated. The riding comes first, and
> feedback on how the bikes handle is what helps most.
>
> Keyboard or gamepad. Windows 64-bit. The controls are in README.txt and in Settings.

Before publishing, play the build and delete any line that is not true yet.

## 4. Pictures

- **Cover image:** 630 x 500 pixels. It is what people see first in lists: the bike, close, in traffic, with the title readable at a small size.
- **Three to five screenshots:** a wheelie in chase view, the helmet view between two rows of cars, a leaned corner, night
  or rain, and the shop.
- **A 20 to 40 second clip** of one good run that ends in a crash, if you can record one.

## 5. Upload a new version later

Raise the version, build the zip again, open **Edit project** on itch.io, upload the new file and remove the old one.
Players keep their save, because it is stored outside the game folder.

When updates become frequent, itch.io's command-line uploader `butler` sends only what changed and lets the itch app
update players automatically.
