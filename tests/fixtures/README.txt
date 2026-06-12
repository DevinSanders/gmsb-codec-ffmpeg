Test fixtures
=============

tiny.mp3
  A 0.4-second, 44.1 kHz stereo MP3 of a synthesized 440 Hz sine tone.
  Generated with FFmpeg's `sine` lavfi source — contains no third-party
  or copyrighted audio:

      ffmpeg -f lavfi -i "sine=frequency=440:duration=0.4:sample_rate=44100" \
             -ac 2 -b:a 128k tiny.mp3

  License: public domain / CC0. Free to redistribute.

  Chosen at 44.1 kHz (not 48 kHz) on purpose so the decode test exercises
  the resampler's 44.1 -> 48 kHz path, matching the host mixer's 48 kHz
  stereo float working format.
