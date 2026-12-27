# The mod's own sounds (tools/sounds.py makes them): footsteps, wall tones, and the glossary that plays and
# explains every sound. The engines cannot move a sound to one ear, so each place has a file of its own.
module MoonAccess
  module Sound
    class << self
      def play(name, volume = 60, pitch = 100)
        MoonAccess.log("[Sound] #{name}") if MoonAccess.tests
        volume = (volume * Settings.volume).round
        Audio.se_play("moonaccess/sounds/" + name, volume, pitch) if volume > 0
      end
    end
  end

  # A soft step for every square the player walks, left and right foot in turn.
  module Steps
    @right = false

    class << self
      def tick
        if !World.map? or @map != $game_map.map_id
          @map = World.map? ? $game_map.map_id : nil
          return @at = World.map? ? World.here : nil
        end
        here = World.here
        return if here == @at
        near = (here[0] - @at[0]).abs + (here[1] - @at[1]).abs <= 2
        @at = here
        sample(@right = !@right) if near and World.control? and Settings.on?("footsteps")
      end

      def sample(right)
        Sound.play(right ? "step2" : "step1", 35)
      end
    end
  end

  # For the nearest blocked step up, down, left and right: a short tone, again and again, loudest when the very
  # next step is blocked, fainter one and two squares further, silent beyond that. Off until switched on.
  module WallTones
    LOUD = [45, 22, 10]
    EVERY = 24 # frames

    class << self
      def tick
        return if !Settings.on?("walltones") or !World.control?
        @count = (@count || 0) + 1
        return if @count % EVERY != 0
        World.fresh
        for d in World::DIRS
          far = distance(d)
          sample(d, LOUD[far]) if far
        end
      end

      def distance(d)
        at = World.here
        3.times do |n|
          return n if !World.open?(at, d)
          at = World.step(at, d)
        end
        nil
      end

      def sample(d, loud = LOUD[0])
        Sound.play("wall#{d}", loud)
      end
    end
  end

  # In the settings: up and down move through the sounds, right or Enter plays one.
  module Glossary
    extend Words

    class << self
      # [name, what it means, [[frames to wait, sound, volume, pitch]...]]
      def list
        all = [[t("Footsteps"), t("A soft step for every tile you walk, left and right foot in turn."),
                (0..3).collect { |i| [i == 0 ? 0 : 14, "step#{i % 2 + 1}", 35, 100] }]]
        how = {8 => k("a high tone in both ears"), 2 => k("a low tone in both ears"), 4 => k("a middle tone in the left ear"), 6 => k("a middle tone in the right ear")}
        for d in [8, 2, 4, 6]
          all.push([tf("Wall tone, {0}", World.side_word(d)),
                    tf("{0}: something blocks your way {1}. You hear it as for a wall right next to you, then as for one two tiles away. Wall tones are off until you switch them on.", MoonAccess.cap(t(how[d])), World.toward(d)),
                    [[0, "wall#{d}", WallTones::LOUD[0], 100], [24, "wall#{d}", WallTones::LOUD[2], 100]]])
        end
        if $moon_game != "m2"
          above = World.side(8)
          below = World.side(2)
          all.push([t("Danger close by, on your left"), t("A buzzing pulse in the left ear, fast and loud: an enemy or trap one or two steps away. The closer it is, the faster and louder."), pulses("danger13", 8, 90, 7)])
          all.push([t("Danger far away, on your right"), t("A slow, quiet buzz in the right ear: a danger several steps away."), pulses("danger53", 28, 35, 3)])
          all.push([tf("Danger {0}, then {1}", above, below), tf("A higher buzz means the danger is {0}; a lower one, {1}.", above, below), pulses("danger35", 14, 70, 3) + pulses("danger31", 14, 70, 3)])
          all.push([t("A trap that stays put"), t("A much higher buzz: something that does not walk around, such as spikes in the floor."), pulses("danger33", 14, 70, 4, 150)]) if $moon_game == "main"
        end
        if $moon_game == "main"
          all.push([t("Whac-a-mole: a mole comes up"), t("A tone for each mole: left ear, middle or right ear for its column; high, medium or low for its row. You hear the top left hole, the middle one, then the bottom right."),
                    [1, 5, 9].collect { |hole| [hole == 1 ? 0 : 24, "mole#{hole}", 80, 100] }])
          all.push([t("Whac-a-mole: the mallet moves"), t("A soft click from the hole the mallet is now over, in the same place as that hole's tone."),
                    [1, 2, 3, 6, 9].collect { |hole| [hole == 1 ? 0 : 10, "mallet#{hole}", 40, 100] }])
          all.push([t("Whac-a-mole: hit now"), t("Two quick high clicks: the mallet is over a mole. Press <Enter> to hit it."), [[0, "hit", 70, 100]]])
        end
        all
      end

      def pulses(name, every, volume, n, pitch = 100)
        (1..n).collect { |i| [i == 1 ? 6 : every, name, volume, pitch] }
      end

      def run
        all = list
        at = 0
        playing = []
        wait = 0
        Voice.say(line(all, at) + " " + t("Up and down to move, <Enter> to hear it, <M> to go back."))
        loop do
          MoonAccess.frame
          Input.update
          keys = Keys.pressed
          if !playing.empty?
            wait -= 1
            while !playing.empty? and wait <= 0
              pause, name, volume, pitch = playing.shift
              Sound.play(name, volume, pitch)
              wait = playing.empty? ? 0 : playing[0][0]
            end
          end
          if keys.include?("m") or Input.trigger?(Input::B) or Input.trigger?(Input::LEFT)
            break
          elsif Input.repeat?(Input::DOWN) or Input.repeat?(Input::UP)
            at = (at + (Input.repeat?(Input::DOWN) ? 1 : -1)) % all.size
            playing = []
            Voice.say(line(all, at))
          elsif keys.include?("k")
            Voice.say(line(all, at))
          elsif Input.trigger?(Input::RIGHT) or Input.trigger?(Input::C)
            playing = all[at][2].dup
            wait = playing[0][0]
          end
        end
      end

      def line(all, at)
        "#{all[at][0]}. #{all[at][1]} #{of(at + 1, all.size)}"
      end
    end
  end
end
MoonAccess.on_tick("steps") { MoonAccess::Steps.tick }
MoonAccess.on_tick("wall tones") { MoonAccess::WallTones.tick }
