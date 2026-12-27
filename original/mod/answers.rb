# What the game only shows: the small pictures over people's heads, a light going on, a lift opening, a door
# that stays shut, the barrier round a memento breaking, and the row of Johns in the first game.
module MoonAccess
  # Show Animation (command 207). These numbers are the ones whose picture means something; the others are
  # flashes of colour, turning tiles, or sound only. The three games share the list.
  module Emotes
    extend Words
    ASLEEP = k("asleep")
    EXCITED = k("excited")
    WORDS = {1 => k("exclamation mark"), 2 => k("question mark"), 14 => k("question mark in a speech bubble"), 6 => k("three dots"),
             3 => EXCITED, 8 => EXCITED, 15 => EXCITED, 4 => k("sweating"), 7 => k("skull and crossbones, cursing"),
             89 => ASLEEP, 91 => ASLEEP}
    BIRD = k("Small bird") # up in a tree; no person, so the list does not have it
    @shown = {}

    class << self
      def shown(number, character, here)
        word = WORDS[number]
        return if word == nil or character == nil or !Settings.on?("emotes")
        who = name(character, here)
        text = who != "" ? "#{t(who)}: #{t(word)}." : MoonAccess.cap(t(word)) + "."
        # Some repeat for as long as the place is on the screen. Twice says it; then only after a pause.
        now = Time.now
        if @map != $game_map.map_id
          @map = $game_map.map_id
          @shown = {}
        end
        asleep = (word == ASLEEP)
        at, row = @shown[text]
        before = (at != nil and now - at < (asleep ? 60 : 8))
        return @shown[text] = [now, row] if before and now - at < 1.5 and !asleep
        row = before ? row + 1 : 1
        @shown[text] = [now, row]
        Talk.between(text) if row <= (asleep ? 1 : 2)
      end

      def name(character, here)
        return Names.person(character.character_name.to_s) || "" if character.equal?($game_player)
        return BIRD if character.character_name.to_s =~ /\A16[56]-Small0[78]/i
        List.person(character) || (Info.classify(character) || [])[1] || Names.person(character.character_name.to_s) || ""
      end
    end
  end

  module Answers
    extend Words

    class << self
      # Before a command of an event is run.
      def command(event_id, map, list, index)
        c = list[index]
        return if c == nil or c.code != 121 && index != 0 or event_id <= 0 or map != $game_map.map_id
        event = $game_map.events[event_id]
        return if event == nil
        text = c.code == 121 ? changed(event, c) : nil
        text ||= t("The door stays shut.") if index == 0 and shut?(event, list)
        text ||= t("A block moves out of the way.") if index == 0 and event.trigger == 1 and named?(event, /\AFloor switch/)
        Voice.news(text) if text
      end

      def changed(event, c)
        on = (c.parameters[2] == 0)
        for id in c.parameters[0]..c.parameters[1]
          name = World.switch_name(id)
          if event.character_name.to_s.strip.downcase == "c_powder"
            return on ? t("Light on.") : t("Light off.") if name !~ /\Aturned on/
          elsif name == "elev = open"
            return on ? t("The elevator doors open.") : t("The elevator doors close.")
          elsif name =~ /\A4F gate open/
            return on ? t("The door opens.") : t("The door closes.")
          elsif on and name =~ /\Aelev/ and event.trigger == 0
            return t("The elevator doors open.")
          end
        end
        nil
      end

      # A page of one sound and a wait.
      def shut?(event, list)
        return false if event.trigger != 0 or list.any? { |c| ![0, 106, 108, 250, 408].include?(c.code) }
        list.any? { |c| c.code == 250 } and named?(event, /door\z/i)
      end

      def named?(event, pattern)
        kind, name = Info.classify(event)
        name != nil and (name =~ pattern) != nil
      end
    end
  end

  # First game: the barrier round a memento breaks once every link has hit it (switch 577).
  module Barrier
    class << self
      def tick
        return if $moon_game != "main" or !World.map?
        now = ($game_switches[577] == true)
        Voice.news(Lang.t("The barrier around the memento breaks.")) if now and @broken == false and @map == $game_map.map_id
        @broken = now
        @map = $game_map.map_id
      end
    end
  end

  # First game, map 110: six Johns in a row, each with four mementos at his corners, two squares up or down and
  # two left or right. Action on a John turns his mementos round him. The light starts at the very old John on
  # the right; variable 64 goes up by one each time it passes to the next.
  module Row
    extend Words
    PLATYPUS = k("toy platypus")
    BACKPACK = k("backpack")
    THINGS = [k("blue and orange paper rabbit"), k("umbrella"), PLATYPUS, k("wild flowers"),
              k("jar of olives"), k("note"), k("yellow paper rabbit"), k("toy platypus lying down"),
              BACKPACK, k("Animorphs book"), k("dead squirrel"), k("handbag"),
              k("clock"), PLATYPUS, BACKPACK, k("soccer ball")]
    CORNERS = [[-2, -2], [-2, 2], [2, -2], [2, 2]]

    class John
      attr_reader :event, :name, :corners

      def initialize(event, corners)
        @event = event
        @name = (Info.classify(event) || [])[1] || Names.person(event.character_name) || Lang.english("John")
        @corners = corners
      end

      def settled?
        !@corners.include?(nil) and !@event.moving?
      end
    end

    class << self
      attr_reader :light

      def johns
        mementos = {}
        people = []
        for event in World.events
          next if !World.alive?(event)
          graphic = event.character_name.to_s.strip.downcase
          if graphic == "mementos"
            mementos[[event.x, event.y]] = (event.direction / 2 - 1) * 4 + event.pattern if !event.moving?
          elsif graphic[0, 5] == "john "
            people.push(event)
          end
        end
        return nil if mementos.size < 8
        row = people.collect { |event| John.new(event, CORNERS.collect { |x, y| mementos[[event.x + x, event.y + y]] }) }
        row = row.select { |john| john.corners.any? { |c| c } }
        row.size > 1 ? row.sort_by { |john| -john.event.x } : nil
      end

      # Said after a while of stillness only: while they turn, some squares stand empty.
      def tick
        return if $moon_game != "main" or !World.map?
        if @map != $game_map.map_id
          @map = $game_map.map_id
          @seen = {}
          @turns = {}
          @faced = @light = @johns = nil
        end
        return if @map != 110 or (@count = (@count || 0) + 1) % 8 != 0
        @johns = row = johns
        return if row == nil
        light = $game_variables[64].to_i
        if @light and light > @light
          for n in (@light + 1)..light
            Voice.queue(tf("The light passes from {0} to {1}.", t(row[n - 1].name), t(row[n].name))) if n < row.size
          end
        end
        @turns = {} if light != @light
        @light = light
        front = World.step(World.here, $game_player.direction)
        faced = row.find { |john| [john.event.x, john.event.y] == front }
        for john in row
          next if !john.settled?
          id = john.event.id
          if @seen[id] and @seen[id] != john.corners
            @turns[id] = (@turns[id] || 0) + 1
            Voice.queue("#{corners(john)} #{lines(row, john)}")
            @faced = id if john.equal?(faced)
          end
          @seen[id] = john.corners
        end
        return @faced = nil if faced == nil
        return if faced.event.id == @faced or !faced.settled?
        @faced = faced.event.id
        Voice.queue("#{corners(faced)} #{lines(row, faced)}")
      end

      def corners(john)
        a = john.corners.collect { |c| c ? t(THINGS[c]) : t("nothing") }
        "#{t(john.name)}. " + case Settings.value("directions")
        when 1 then tf("West side: north {0}, south {1}. East side: north {2}, south {3}.", *a)
        when 2 then tf("9 o'clock side: 12 o'clock {0}, 6 o'clock {1}. 3 o'clock side: 12 o'clock {2}, 6 o'clock {3}.", *a)
        else tf("Left side: top {0}, bottom {1}. Right side: top {2}, bottom {3}.", *a)
        end
      end

      # The mementos that match across the gap on either side. The row goes from right to left.
      def lines(row, john)
        i = row.index(john)
        parts = []
        pair(parts, row[i + 1], john, john) if row[i + 1]
        pair(parts, john, row[i - 1], john) if i > 0
        parts.join(" ")
      end

      def pair(parts, left, right, john)
        other = left.equal?(john) ? right : left
        [[2, 0, true], [3, 1, false]].each do |l, r, top|
          thing = left.corners[l]
          parts.push(matching(t(THINGS[thing]), t(other.name), top)) if thing and thing == right.corners[r]
        end
      end

      def matching(thing, who, top)
        case Settings.value("directions")
        when 1 then top ? tf("Matching {0} with {1}, at the north.", thing, who) : tf("Matching {0} with {1}, at the south.", thing, who)
        when 2 then top ? tf("Matching {0} with {1}, at 12 o'clock.", thing, who) : tf("Matching {0} with {1}, at 6 o'clock.", thing, who)
        else top ? tf("Matching {0} with {1}, at the top.", thing, who) : tf("Matching {0} with {1}, at the bottom.", thing, who)
        end
      end

      # For the test player: the John to turn next, by what the mod says. nil: nothing to turn now.
      def test_target
        return nil if @johns == nil or @map != 110 or @light == nil or @light >= 4 or @johns[@light + 1] == nil
        right = @johns[@light]
        left = @johns[@light + 1]
        return nil if !left.settled? or !right.settled?
        return nil if left.corners[2] == right.corners[0] or left.corners[3] == right.corners[1]
        if (@turns[left.event.id] || 0) >= 4
          @turns[left.event.id] = 0
          return right.event
        end
        left.event
      end
    end
  end
end

MoonAccess.on_install("answers") do
  class ::Interpreter
    alias moon_answers_command execute_command
    def execute_command
      MoonAccess.guard("answers") { MoonAccess::Answers.command(@event_id, @map_id, @list, @index) } if @list and @event_id
      moon_answers_command
    end

    alias moon_command_207 command_207
    def command_207
      MoonAccess.guard("over heads") { MoonAccess::Emotes.shown(@parameters[1], get_character(@parameters[0]), @event_id) }
      moon_command_207
    end
  end
end
MoonAccess.on_tick("barrier") { MoonAccess::Barrier.tick }
MoonAccess.on_tick("row of Johns") { MoonAccess::Row.tick }

module MoonAccess
  # A fault of the first game: a scene that waits for everybody to finish walking (command 210) waits for good when
  # one of them is off the screen, because its anti-lag script (108) does not move those. It happens on the cliff
  # (map 47): come back there after the scene, jump down from the ledge, and John, far above, holds the player.
  # After two seconds of that the ones off the screen are moved on, as the game does with those in view.
  module Freed
    class << self
      def tick
        return if $moon_game != "main" or !World.map?
        one = $game_system.map_interpreter
        if !one.running? or !MoonAccess.iv(one, :@move_route_waiting) or $game_player.move_route_forcing
          return @since = nil
        end
        held = $game_map.events.values.select { |event| event.move_route_forcing }
        return @since = nil if held.empty? or held.any? { |event| event.inrange_map == 1 or [3, 4].include?(event.trigger) }
        @since ||= Graphics.frame_count
        return if Graphics.frame_count - @since < 80
        MoonAccess.log("[Freed] #{held.collect { |event| event.id }.inspect} on map #{$game_map.map_id}") if Graphics.frame_count - @since == 80
        held.each { |event| event.update }
      end
    end
  end
end
MoonAccess.on_tick("freed") { MoonAccess::Freed.tick }
