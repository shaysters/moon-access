# The mod's keys, and what the game may see of them. The game's own Input only knows its own buttons, so
# the keyboard is read directly: MKXP.raw_key_states on mkxp (SDL key positions), GetAsyncKeyState on
# RPG Maker XP's runtime.
#
# A blind player goes by the letter on a key, not by its place. RPG Maker XP's runtime reads letters, whatever the
# keyboard. mkxp reads places on a US keyboard, so there our voice program, which can ask Windows, writes down what
# each place has on it (moonaccess/keyboard.txt), and the mod's letters are looked up in that. The four signs that
# stand in for Page Up and its neighbours go by place on every keyboard, and are called what is printed there.
module MoonAccess
  module Keys
    extend Words
    # name => [SDL scancode, Windows virtual key]
    CODES = {"next" => [78, 0x22], "previous" => [75, 0x21], "next kind" => [77, 0x23], "previous kind" => [74, 0x24],
             "period" => [55, 0xBE], "comma" => [54, 0xBC], "right bracket" => [48, 0xDD], "left bracket" => [47, 0xDB],
             "k" => [14, 0x4B], "c" => [6, 0x43], "n" => [17, 0x4E], "g" => [10, 0x47], "f" => [9, 0x46], "m" => [16, 0x4D], "o" => [18, 0x4F]}
    # The same four keys for keyboards without Page Up, Page Down, Home and End. Both sets always work.
    SAME = {"period" => "next", "comma" => "previous", "right bracket" => "next kind", "left bracket" => "previous kind"}
    SCAN = {"comma" => 0x33, "period" => 0x34, "left bracket" => 0x1A, "right bracket" => 0x1B} # Windows' numbers for these places
    GAMES = [20, 26, 4, 22, 7, 29, 27, 6] # the places mkxp reads for the game: Q W A S D Z X C
    ENTER = [[40, 0x0D], [44, 0x20], [88, 0x0D]]
    BOARD = MoonAccess::DIR + "keyboard.txt"
    @codes = CODES
    @signs = {} # SDL scancode => what is on that key
    @down = {}
    @up = {} # when each key was let go, in frames
    @frame = 0
    @fake = []

    class << self
      attr_reader :fake

      def setup
        return File.exist?(BOARD) && File.delete(BOARD) if defined?(MKXP)
        map = Win32API.new("user32", "MapVirtualKeyW", "ii", "i")
        @codes = CODES.dup
        for name, scan in SCAN
          key = map.call(scan, 1)
          next if key == 0
          @codes[name] = [CODES[name][0], key]
          sign = map.call(key, 2) & 0x7FFF
          @signs[CODES[name][0]] = [sign].pack("U") if sign > 0x20
        end
        @state = Win32API.new("user32", "GetAsyncKeyState", "i", "i")
        @front = Win32API.new("user32", "GetForegroundWindow", "", "l")
        @owner = Win32API.new("user32", "GetWindowThreadProcessId", "lp", "l")
        @me = Win32API.new("kernel32", "GetCurrentProcessId", "", "l").call
      end

      # Asked once a frame; a game in the background hears no keys.
      def read
        @frame += 1
        if defined?(MKXP)
          # Of all keys only in front: a game in the background gets none from SDL.
          @raw = MKXP.raw_key_states
          keyboard if (@reads = (@reads || 0) + 1) % 40 == 1
        else
          pid = [0].pack("l")
          @owner.call(@front.call, pid)
          @mine = (pid.unpack("l")[0] == @me)
        end
      end

      # What our voice program has written about the keyboard; again when the player switches to another one.
      def keyboard
        return if !File.exist?(BOARD) or (made = File.mtime(BOARD)) == @made
        @made = made
        @signs = {}
        for line in MoonAccess.utf8(File.open(BOARD, "rb") { |f| f.read }).split("\n")
          place, sign = line.split(" ")
          @signs[place.to_i] = sign if sign
        end
        @codes = CODES.dup
        for name, codes in CODES
          @codes[name] = [place(name, codes[0]), codes[1]] if name.size == 1
        end
        moved = @codes.keys.select { |name| @codes[name][0] != CODES[name][0] }
        MoonAccess.log("[Keys] keyboard read, #{@signs.size} keys#{moved.empty? ? '' : ', moved: ' + moved.join(' ')}")
      end

      # Where a letter is. One of the mod's never moves onto a key that the game reads, or that already has a meaning.
      def place(letter, home)
        at = @signs.keys.sort.find { |one| @signs[one].downcase == letter.downcase } || home
        at != home && (GAMES.include?(at) || SAME.keys.any? { |name| CODES[name][0] == at }) ? home : at
      end

      # The key for a typed letter, 0 for A to 25 for Z.
      def letter(i)
        sign = (0x41 + i).chr
        [@signs.keys.sort.find { |one| @signs[one].upcase == sign } || 4 + i, 0x41 + i]
      end

      # What is on a key that the game reads by its place on mkxp, such as W for shooting up: Z on a French keyboard.
      def at(letter)
        sign = @signs[4 + letter.downcase.unpack("C")[0] - 0x61].to_s.upcase
        defined?(MKXP) && sign =~ /\A[A-Z]\z/ ? sign : letter.upcase
      end

      # Screen readers often skip a lone sign, so the signs have names.
      def sign(name)
        sign = @signs[CODES[name][0]]
        return t(name) if sign == nil
        names = {"," => k("comma"), "." => k("period"), "[" => k("left bracket"), "]" => k("right bracket"), ";" => k("semicolon"),
                 ":" => k("colon"), "+" => k("plus"), "$" => k("dollar sign"), "@" => k("at sign"), "^" => k("circumflex accent"),
                 "\302\264" => k("acute accent"), "`" => k("grave accent")}
        found = names.keys.find { |one| MoonAccess.utf8(one) == sign }
        found ? t(names[found]) : Lang.cap(sign)
      end

      def held?(codes)
        if defined?(MKXP)
          state = @raw && @raw[codes[0]]
          state = state.ord if state.is_a?(String) # mkxp gives all 512 keys as one string of bytes
          state != nil and state != false and state != 0
        else
          @mine and @state.call(codes[1]) & 0x8000 != 0
        end
      end

      # Names of the mod's keys that went down since the last frame.
      def pressed
        read
        new = @fake.dup
        @fake.clear
        for name, codes in @codes
          now = held?(codes)
          new.push(SAME[name] || name) if now and !@down[name]
          @up[name] = @frame if @down[name] and !now
          @down[name] = now
        end
        new + pad
      end

      # A controller. The engines read it themselves, and the player sets its buttons in the game's own F1
      # window; the games use only two of the eight (confirm, menu) while the player walks. On the keyboard the
      # same buttons are Q, W, A, S and D, so those work as well. NASA's shooting (switch 760) needs them itself.
      def pad
        @pads ||= [[Input::L, "previous"], [Input::R, "next"], [Input::X, "g"], [Input::Y, "k"], [Input::Z, "f"]]
        new = []
        busy = ($moon_game != "m2" and $game_switches != nil and ($game_switches[760] or (World.map? and $game_map.map_id == 129 and $game_switches[485])))
        for button, name in @pads
          now = Input.press?(button)
          new.push(Puzzle.playing? ? {"g" => "n", "k" => "c"}[name] : name) if now and !@down[button] and !busy
          @down[button] = now
        end
        new.compact
      end

      # Page Up, Page Down and C are also buttons of the game (L, R and confirm). While they work for the mod,
      # the game must not hear them; Enter and Space still confirm. The game looks at the keyboard a moment before or
      # after we do: it still has a key down that was just let go (each real press of Page Down was taken for one on
      # the keyboard and one on a controller, and went two items on, 2026-12-26), or already has one we have not seen.
      def ours?(button)
        case button
        when Input::C then ours_now?("c") and !ENTER.any? { |codes| held?(codes) }
        when Input::L then ours_now?("previous")
        when Input::R then ours_now?("next")
        end
      end

      def ours_now?(name)
        return true if @down[name] or @frame - (@up[name] || -9) < 4
        @raw = MKXP.raw_key_states if defined?(MKXP)
        held?(@codes[name])
      end

      # What the player calls the four keys, for spoken hints.
      def word(name)
        compact = Settings.on?("compact")
        case name
        when "next" then compact ? sign("period") : t("Page Down")
        when "next kind" then compact ? sign("right bracket") : t("End")
        end
      end
    end
  end
end

MoonAccess.on_install("keys") do
  MoonAccess::Keys.setup
  module ::Input
    class << self
      alias moon_keys_trigger trigger?
      alias moon_keys_repeat repeat?
      alias moon_keys_press press?
      def trigger?(key)
        !MoonAccess::Keys.ours?(key) and moon_keys_trigger(key)
      end

      def repeat?(key)
        !MoonAccess::Keys.ours?(key) and moon_keys_repeat(key)
      end

      def press?(key)
        !MoonAccess::Keys.ours?(key) and moon_keys_press(key)
      end
    end
  end
end
