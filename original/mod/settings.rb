# The mod's settings: a list opened with M, changed with left and right, kept in moonaccess/settings.txt.
# While it is open the game stands still. Help that makes the game easier is off until switched on.
module MoonAccess
  module Settings
    extend Words
    FILE = MoonAccess::DIR + "settings.txt"
    INSTALLER = MoonAccess::DIR + "installer.txt"
    OFF = [k("off"), k("on")]
    # [key, name, choices (or how many steps of ten percent), what it is at first, the games it is for (nil: all), what it means]
    LIST = [["footsteps", k("Footsteps"), OFF, 1, nil, k("A soft step for every tile you walk.")],
            ["walltones", k("Wall tones"), OFF, 0, nil, k("Quiet tones for walls near you.")],
            ["directions", k("Directions"), [k("up, down, left and right"), k("north, south, east and west"), k("clock face")], 0, nil,
             k("How directions are said. Up on the screen is north, and 12 o'clock. Keys keep their own names.")],
            ["bumps", k("Say what blocks the way"), OFF, 1, nil, k("What you walk against: a wall, a person or a thing.")],
            ["dangers", k("Danger sounds"), OFF, 1, ["main", "m1"], k("A buzzing sound for each enemy or trap near you.")],
            ["places", k("Say place names"), OFF, 1, nil, k("The name of a place when you arrive.")],
            ["pictures", k("Describe pictures"), OFF, 1, nil, k("Drawings and pictures shown on the screen.")],
            ["scenes", k("Describe scenes"), OFF, 1, nil, k("What happens in the story: who comes, goes or turns away.")],
            ["emotes", k("Say what appears over heads"), OFF, 1, nil, k("Exclamation marks, question marks and other small pictures over people.")],
            ["hints", k("Puzzle hints"), OFF, 0, ["main"], k("In a memento puzzle, <N> tells you a line to turn over.")],
            ["skip", k("Skipping puzzles"), OFF, 0, ["main"], k("In a memento puzzle, <End>, twice, skips it.")],
            ["speed", k("Speed of action parts"), 8, 0, ["main"], k("Lower gives you more time: whac-a-mole and the places with enemies run slower.")],
            ["speed", k("Speed of action parts"), 8, 0, ["m1"], k("Lower gives you more time: Neil's game runs slower, enemies and you alike.")],
            ["hearts", k("Lose hearts in Neil's game"), OFF, 1, ["m1"], k("Off means an enemy that hits you takes no heart, so you never start a level over.")],
            ["holdshots", k("Hold back shots where there is no gap"), OFF, 1, ["m1"],
             k("In Neil's game, some shots come too close together for anyone to get by. The mod then keeps the next one away for you. When there is no way out among the enemies, none of them can hurt you until the next safe square.")],
            ["holdshots", k("Keep shot zombies down when there are too many"), OFF, 1, ["main"],
             k("In the school hallway, zombies you shot get up again after 4 seconds, sometimes faster than anyone can shoot. The mod then keeps them down until you are past. When something thrown at you leaves no way to dodge, the mod makes it miss you. A zombie can only hurt you once you have had time to shoot it.")],
            ["peoplewait", k("People wait when you are guided to them"), OFF, 1, nil,
             k("Someone who walks about stands still once the guide has brought you to them, until you walk on.")],
            ["volume", k("Volume of the mod's sounds"), 11, 10, nil, ""],
            ["language", k("Language of the mod"), [k("the same as the game")] + Lang::ALL.collect { |one| one[1] }, 0, nil,
             k("The language of everything the mod itself says. The game's own texts stay in the language of the game.")],
            ["compact", k("Keyboard layout"), [k("full"), k("compact")], 0, nil,
             k("Compact is for keyboards without Page Up, Page Down, Home and End: <previous> and <next> choose the previous and next item, <first> and <last> the previous and next group. The full keys keep working.")],
            ["updates", k("Announce updates"), OFF, 1, nil,
             k("When a newer version of the mod is out, you hear it as soon as you open a game. The mod asks GitHub once at every start and sends nothing else.")],
            ["glossary", k("Sound glossary"), nil, 0, nil, k("Every sound of the mod and what it means. <Enter> opens it.")]]
    @values = {}
    @open = false

    class << self
      attr_reader :open

      def value(name)
        return @values[name] if @values[name] != nil
        line = LIST.find { |entry| entry[0] == name }
        line ? line[3] : 0
      end

      def on?(name)
        value(name) == 1
      end

      def volume
        value("volume") / 10.0
      end

      # How fast the parts with enemies and whac-a-mole run: 1 is the game's own speed.
      def speed
        1 - value("speed") / 10.0
      end

      # Those that mean something in this game.
      def shown
        LIST.select { |entry| entry[4] == nil or entry[4].include?($moon_game) }
      end

      # The installer asks for the keyboard and leaves the answer beside the mod. It counts once, so whoever chose last, in
      # the installer or here, has their way.
      def load
        load_chosen
        return if MoonAccess.tests or !File.exist?(INSTALLER)
        answer = File.open(INSTALLER) { |f| f.read }.strip
        return if answer == "" or answer == @asked
        @asked = answer
        set("compact", answer == "compact" ? 1 : 0)
        save
      rescue SystemCallError, IOError
        MoonAccess.log("the installer's answer was not read: #{$!.message}")
      end

      def load_chosen
        return if !File.exist?(FILE)
        text = File.open(FILE) { |f| f.read }
        for line in text.split("\n")
          name, number = line.split("=")
          entry = LIST.find { |one| one[0] == name }
          @asked = number.to_s.strip if name == "installer"
          @values[name] = number.to_i if entry and entry[2] and number.to_i.between?(0, count(entry) - 1)
        end
      end

      def save
        names = LIST.select { |entry| entry[2] }.collect { |entry| entry[0] }.uniq
        File.open(FILE, "w") { |f| names.each { |name| f.puts("#{name}=#{value(name)}") }; f.puts("installer=#{@asked}") }
      end

      # How many choices there are.
      def count(entry)
        entry[2].is_a?(Array) ? entry[2].size : entry[2]
      end

      # The choice as it is said.
      def chosen(entry)
        name, title, words = entry
        n = value(name)
        return tn(Glossary.list.size, "{0} sound", "{0} sounds", Glossary.list.size) if words == nil
        return tf("{0} percent", name == "speed" ? 100 - n * 10 : n * 10) if !words.is_a?(Array)
        name == "language" && n > 0 ? words[n] : t(words[n])
      end

      # The O key.
      def wall_tones
        set("walltones", on?("walltones") ? 0 : 1)
        save
        Voice.say(on?("walltones") ? t("Wall tones on.") : t("Wall tones off."))
      end

      def set(name, number)
        @values[name] = number
      end

      # Runs until it is closed. The game's own loop waits, as it does for a message box.
      def run
        @open = true
        @at = 0
        Voice.say("#{t('Mod settings.')} #{line} " + t("Up and down to move, left and right to change, <M> to close."))
        loop do
          MoonAccess.frame
          Input.update
          keys = Keys.pressed
          if keys.include?("m") or Input.trigger?(Input::B)
            break
          elsif Input.repeat?(Input::DOWN)
            step(1)
          elsif Input.repeat?(Input::UP)
            step(-1)
          elsif Input.repeat?(Input::RIGHT) or Input.trigger?(Input::C)
            change(1)
          elsif Input.repeat?(Input::LEFT)
            change(-1)
          elsif keys.include?("previous kind")
            step(-@at)
          elsif keys.include?("next kind")
            step(-1 - @at)
          elsif keys.include?("k")
            Voice.say(line)
          end
        end
        save
        Voice.say(t("Closed."))
        Input.update
      ensure
        @open = false
      end

      def step(by)
        @at = (@at + by) % shown.size
        Voice.say(line)
      end

      def change(by)
        entry = shown[@at]
        name = entry[0]
        if entry[2] == nil
          return Voice.say(line) if by < 0
          Glossary.run
          return Voice.say(line)
        end
        n = value(name) + by
        # A row of numbers has two ends; other choices go round. For the speed, right is faster.
        n = value(name) - by if name == "speed"
        n = entry[2].is_a?(Array) ? n % entry[2].size : [[n, 0].max, entry[2] - 1].min
        set(name, n)
        Voice.say(MoonAccess.cap(chosen(entry)) + ".")
      end

      def line
        entry = shown[@at]
        "#{t(entry[1])}, #{MoonAccess.utf8(chosen(entry))}. #{of(@at + 1, shown.size)} #{t(entry[5])}".strip
      end
    end
  end
end

MoonAccess::Settings.load
