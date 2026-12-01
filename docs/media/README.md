# Demo media

All of these were recorded in the Unity editor (the game's simulator). The blue figure is a **simulated player**
(`Game/Demo/DemoDancer.cs`). It dances a moment behind the coach, and its body is fed to the game exactly like the
headset's body tracking, so the ratings, combo, score and robot reactions are the game really reacting. The music is
by Kevin MacLeod (incompetech.com), licensed CC BY 4.0. Encendido is Reachoreo's own click track.

## GIFs (`gifs/`)

| File | Shows |
|---|---|
| [`dance-with-the-coach.gif`](gifs/dance-with-the-coach.gif) | Dance with the coach, *Notanico Merengue*, in the SRC dance studio: the player, the coach and its reflection, the two Reachy Minis, a "Great!" rating, the combo and the score. |
| [`choosing-a-song.gif`](gifs/choosing-a-song.gif) | From the main menu to the song list: songs by genre, with tempo, length and difficulty. |
| [`follow-me.gif`](gifs/follow-me.gif) | Follow me: the Reachys copy the player's head, body and hands. |
| [`companion-robots.gif`](gifs/companion-robots.gif) | *Zazie* (swing) with Stretch 3 (left), gitamini (front) and Sprout (right) following the coach on the beat. The player is hidden here, so every count is rated Miss. |

## Video (`videos/`)

| File | Shows |
|---|---|
| [`level-zazie-swing.mp4`](videos/level-zazie-swing.mp4) (42 s, 5.6 MB, with sound) | A whole level: *Zazie* (swing / Charleston) from three angles: wide, first person, from the side. [`level-zazie-swing-preview.jpg`](videos/level-zazie-swing-preview.jpg) is its preview. |

## Screenshots (`screenshots/`)

| File | Shows |
|---|---|
| [`main-menu.jpg`](screenshots/main-menu.jpg) | The main menu: Dance with the coach, Freestyle with Reachy, How to play, Settings. |
| [`song-selection.jpg`](screenshots/song-selection.jpg) | Choosing a song by genre, with favourites (hearts) and the song's details. |
| [`setup-more-robots.jpg`](screenshots/setup-more-robots.jpg) | Setting up a dance: part, place, Reachys, **More robots (this song)**, coach view, count-in, audio. |
| [`dance-with-the-coach-wide.jpg`](screenshots/dance-with-the-coach-wide.jpg) | *Notanico Merengue*, wide view. |
| [`dance-with-the-coach-first-person.jpg`](screenshots/dance-with-the-coach-first-person.jpg) | The same dance as the player sees it in the headset. |
| [`freestyle-with-reachy.jpg`](screenshots/freestyle-with-reachy.jpg) | Freestyle with Reachy: a "Great!" rating and a 23 combo while improvising. |
| [`follow-me.jpg`](screenshots/follow-me.jpg) | Follow me, wide view. |
| [`reachy-moods.jpg`](screenshots/reachy-moods.jpg) | A Reachy Mini up close, playing one of its moods (expressions from Pollen Robotics' emotions library). |
| [`results-summary.jpg`](screenshots/results-summary.jpg) | The results after a dance: points, best combo, ratings, sync. |
| [`place-hoover-tower.jpg`](screenshots/place-hoover-tower.jpg) | Dancing at Hoover Tower plaza. |
| [`companion-robots-dancing.jpg`](screenshots/companion-robots-dancing.jpg) | Stretch 3 and Sprout dancing next to the coach and the Reachys. |

## Adding media

Use only music you can share (no personal songs), keep GIFs under about 2 MB (560 px wide, 12 fps) and videos under
10 MB, and add a line to the tables above. **Reachoreo > Presentation > Capture everything** records fresh clips into
`~/Downloads/Final Project Robots and Arts Presentation`. To turn a clip into a GIF:

```bash
ffmpeg -ss 6 -t 6 -i clip.mp4 -vf "fps=12,scale=560:-1:flags=lanczos,split[a][b];[a]palettegen=max_colors=128:stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4" out.gif
```
