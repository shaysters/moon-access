# The whac-a-mole machine by ear (first game, map 82, the keyboard version). Nine holes, three rows of
# three. A mole stays up a second and a half; the arrow keys move the mallet, Enter hits.
#
# Read from the map's events: 9, 10 and 12 switch 387 to 395 on while a mole is up (left to right, top row
# first; event 30 compares them with variables 181 and 182, the mallet's place, 1 to 3), and switch 384 is
# on while the game runs.
module MoonAccess
  module Moles
    extend Words
    HOW = k("This one can be played by ear. There are nine holes, three rows of three, and the mallet starts at the top left. A tone tells you where a mole comes up: left ear, middle or right ear for the column, high, medium or low for the row. Move the mallet with <arrows>. Two quick clicks mean you are over a mole: press <Enter> to hit it.")
    @up = []

    class << self
      attr_reader :heard, :ready, :mallet

      def playing?
        $moon_game == "main" and World.map? and $game_map.map_id == 82 and $game_switches[384] == true and !$game_temp.message_window_showing
      end

      # More about an answer in the choice between the two versions of the game: the last question of the machine
      # (map 71, event 23), "Use mouse" and "Use keyboard/gamepad", whatever they are in the game's language.
      def hint(index)
        return "" if !choosing?
        " " + (index == 0 ? t("This one needs sight.") : t(HOW))
      end

      def choosing?
        return false if $moon_game != "main" or !World.map? or $game_map.map_id != 71 or $game_temp.choices == nil
        event = $game_map.events[23]
        list = event && MoonAccess.iv(event, :@event).pages[0].list
        last = list && list.select { |c| c.code == 102 }[-1]
        last != nil and last.parameters[0].size == 2 and last.parameters[0].collect { |a| Talk.plain(a) } == $game_temp.choices[0, 2].collect { |a| Talk.plain(a) }
      end

      def tick
        if !playing?
          @mallet = @heard = nil
          @ready = false
          @up = []
          return
        end
        x = $game_variables[181].to_i
        y = $game_variables[182].to_i
        at = (y - 1) * 3 + x
        if at != @mallet and x.between?(1, 3) and y.between?(1, 3)
          Sound.play("mallet#{at}", 40) if @mallet
          @mallet = at
          @ready = false
        end
        for hole in 1..9
          now = ($game_switches[386 + hole] == true)
          if now and !@up[hole]
            Sound.play("mole#{hole}", 80)
            @heard = hole
          end
          @up[hole] = now
        end
        ready = (@mallet != nil and @up[@mallet] == true)
        Sound.play("hit", 70) if ready and !@ready
        @ready = ready
      end
    end
  end
end
MoonAccess.on_tick("whac-a-mole") { MoonAccess::Moles.tick }
