# The memento puzzles of the first game (maps 96 to 109), the memory links and the time line.
#
# A picture is cut into tiles; turning a row, a column or the diagonal turns each of its tiles over. It is
# solved when no tile is covered. Read from the game's own switches and variables, as its common events 60 to
# 78 use them: switches 401 to 425 are five rows A to E of five tiles, on = covered. Variable 116 is the
# number of the puzzle, which gives its size: 1-2 rows C-E, columns 1-3; 3-4 rows B-E, columns 1-3; 5-7 rows
# B-E, columns 1-4; 8-10 rows A-E, columns 1-4; 11 and up all. Variable 115 is what is chosen: 1-5 rows A-E,
# 6 the diagonal from the bottom left tile up to the right, 7-11 columns 1-5. Variables 111 and 112 count the
# moves. Arrow keys and Enter are the game's own keys.
module MoonAccess
  module Puzzle
    extend Words
    @playing = @explained = @hint = false

    class << self
      def on?(id)
        $game_switches[id] == true
      end

      def number
        $game_variables[116].to_i
      end

      # A puzzle is on screen and takes keys: started (427), not won (428), not finished (437).
      def playing?
        $moon_game == "main" and World.map? and $game_map.map_id.between?(96, 109) and on?(427) and !on?(428) and !on?(437) and number > 0
      end

      def columns
        number < 5 ? 3 : number < 11 ? 4 : 5
      end

      def top
        number < 3 ? 2 : number < 8 ? 1 : 0
      end

      # The tiles (0 to 24) a choice turns, in reading order; none if this board does not have it.
      def tiles(choice)
        wide = (0...columns).to_a
        high = (top..4).to_a
        if choice.between?(1, 5)
          choice - 1 < top ? [] : wide.collect { |c| (choice - 1) * 5 + c }
        elsif choice == 6
          wide.select { |c| 4 - c >= top }.collect { |c| (4 - c) * 5 + c }
        elsif choice.between?(7, 11)
          choice - 7 >= columns ? [] : high.collect { |r| r * 5 + choice - 7 }
        else
          []
        end
      end

      def board
        (0..24).to_a.select { |i| on?(401 + i) }
      end

      # The fewest lines that clear the board. Each is worth turning once at most.
      def solve
        lines = (1..11).to_a.select { |choice| !tiles(choice).empty? }
        masks = lines.collect { |choice| bits(tiles(choice)) }
        now = bits(board)
        best = nil
        for pick in 0...(1 << lines.size)
          left = now
          used = []
          masks.each_index do |i|
            next if pick & (1 << i) == 0
            left ^= masks[i]
            used.push(lines[i])
          end
          best = used if left == 0 and (best == nil or used.size < best.size)
        end
        best || []
      end

      def bits(list)
        all = 0
        list.each { |i| all |= 1 << i }
        all
      end

      # ---- Words ----

      def name(choice)
        choice == 6 ? t("Diagonal") : choice < 6 ? tf("Row {0}", choice - top) : tf("Column {0}", choice - 6)
      end

      def line(choice)
        list = tiles(choice)
        return "" if list.empty?
        covered = board
        "#{name(choice)}: #{list.collect { |i| covered.include?(i) ? t('covered') : t('clear') }.join(', ')}."
      end

      def chosen
        line($game_variables[115].to_i)
      end

      def moves(n)
        tn(n, "{0} move.", "{0} moves.", n)
      end

      def made
        $game_variables[112].to_i * 10 + $game_variables[111].to_i
      end

      def ideal
        n = solve.size
        n > 0 ? tf("Ideal, {0}", moves(n)) + " " : ""
      end

      def whole
        (top + 1..5).to_a.collect { |choice| line(choice) }.join(" ") + " #{left} #{moves(made)}"
      end

      def left
        tf("{0} covered.", board.size)
      end

      def help
        parts = []
        parts.push(t("<N> tells you a line to turn.")) if Settings.on?("hints")
        parts.push(t("<End>, twice, skips the puzzle.")) if Settings.on?("skip")
        parts.empty? ? t("Hints and skipping can be switched on in the mod settings, <M>.") : parts.join(" ")
      end

      # ---- Every frame ----

      def tick
        if !playing?
          Voice.say(t("Puzzle solved.")) if @playing and (on?(428) or on?(437))
          return @playing = false
        end
        now = Time.now
        covered = board
        choice = $game_variables[115].to_i
        if !@playing
          @playing = true
          @hint = false
          @board = covered
          @choice = choice
          @moved = nil
          how = ""
          if !@explained
            @explained = true
            how = " " + t("Every tile must be clear to show the picture. Choose a row, a column or the diagonal with <arrows>, and press <Enter> to turn all its tiles over. The diagonal goes from the bottom left tile up to the right. <C> reads the whole board.") + " " + help
          end
          return Voice.queue("#{tf('Memento puzzle, {0} rows of {1} tiles.', 5 - top, columns)}#{how} #{ideal}#{whole} #{chosen}")
        end
        # 436: a hint covers the puzzle and the next Enter closes it; 435: it is still coming up.
        up = (on?(436) and !on?(435))
        if up != @hint
          @hint = up
          up ? Voice.queue(t("Press <Enter> to close the hint.")) : Voice.say(t("Hint closed.") + " " + chosen)
        end
        # Tiles turn one after another: say the result once they rest.
        if covered != @board
          @board = covered
          @moved = now
        elsif @moved and now - @moved > 0.5 and !on?(432)
          @moved = nil
          @choice = choice
          Voice.say(made == 0 ? "#{ideal}#{whole} #{chosen}" : "#{chosen} #{left} #{moves(made)}")
        elsif choice != @choice and choice > 0
          @choice = choice
          Voice.say(chosen)
        end
      end

      def key(name)
        @asked = nil if name != "next kind"
        case name
        when "c" then Voice.say(whole)
        when "k" then Voice.say(chosen)
        when "n" then Voice.say(clue)
        when "next kind" then skip
        end
      end

      # The game asks whether an arrow key is down, and again a tenth of a second later (common event 61), so an
      # ordinary tap can move the choice two lines. Here one press is one line. Held for longer, it goes on.
      def arrow(key, down)
        frame = Graphics.frame_count
        press = (@presses ||= {})[key]
        choice = $game_variables[115].to_i
        if down
          press = @presses[key] = [choice, frame, true] if press == nil or !press[2]
          press[0] = choice if frame - press[1] > 16 and (frame - press[1]) % 10 == 0
        elsif press
          press[2] = false
          return @presses.delete(key) && false if frame - press[1] > 6 # a tap shorter than the game's pause still counts
        end
        press != nil and press[0] == choice
      end

      def waiting
        return t("Press <Enter> to close the hint first.") if on?(436) or on?(435)
        return t("Wait until the tiles rest.") if @moved or on?(432)
        nil
      end

      def clue
        return t("Puzzle hints are off. The mod settings, <M>, switch them on.") if !Settings.on?("hints")
        return waiting if waiting
        plan = solve
        return chosen if plan.empty?
        one = plan[0]
        turn = one == 6 ? t("Turn over the diagonal.") : one < 6 ? tf("Turn over row {0}.", one - top) : tf("Turn over column {0}.", one - 6)
        turn + " " + (plan.size == 1 ? t("That solves it.") : tf("After that, {0}", moves(plan.size - 1)))
      end

      # Solves it the way the game sees it: common event 74 waits until no tile is covered. The moves are set
      # to 99 first, so a skipped puzzle does not earn the achievement for the fewest moves.
      def skip
        return Voice.say(t("Skipping puzzles is off. The mod settings, <M>, switch it on.")) if !Settings.on?("skip")
        return Voice.say(waiting) if waiting
        if @asked == nil or Time.now - @asked > 8
          @asked = Time.now
          return Voice.say(t("Skip this puzzle? <press End> again to skip it."))
        end
        @asked = nil
        $game_variables[111] = $game_variables[112] = 9
        (401..425).each { |id| $game_switches[id] = false }
        @board = []
        $game_map.need_refresh = true
        Voice.say(t("Skipped."))
      end
    end
  end

  # Five links open a memento's barrier: variable 31 counts them, switch 7 says they are being collected.
  module Links
    extend Words
    @last = nil

    class << self
      def tick
        return if $moon_game != "main" or $game_variables == nil
        before = @last
        @last = $game_variables[31].to_i
        Voice.news(tf("{0} of {1} memory links.", @last, 5)) if before and @last == before + 1
        Pictures.new_links if before and before > 0 and @last == 0
      end

      def now
        $moon_game == "main" && $game_switches[7] ? tf("{0} of {1} memory links.", $game_variables[31].to_i, 5) : nil
      end
    end
  end

  # The golden bar with six ages of Johnny (picture 48) and its pointer (picture 49, common event 8). The
  # pointer's picture is put at variable 24, "time pter: X"; its arrow is 26 dots further right, and the bar's
  # dividers are where DIVIDERS says, both measured in the pictures.
  module TimeLine
    extend Words
    AGES = [k("a small boy"), k("a youth in a green jacket"), k("a young man"), k("a grown man"), k("a man with grey hair"), k("an old man with white hair")]
    DIVIDERS = [151, 237, 320, 402, 487]
    @age = @said = nil

    class << self
      def tick
        return if $moon_game != "main" or !World.map?
        pointer = $game_screen.pictures[49]
        return if pointer == nil or pointer.name.to_s.downcase != "time zone pointer"
        # On its place in the bar, and shown: it comes in from beside the screen.
        return if (pointer.x - $game_variables[24].to_i).abs > 1 or pointer.y < 0 or pointer.opacity < 64
        tip = pointer.x + 26
        age = DIVIDERS.find_all { |x| tip > x }.size
        now = Time.now
        return if age == @age and now - @said < 120
        @age = age
        @said = now
        Voice.aside(text)
      end

      def text
        tf("Time line of Johnny's life, age {0} of {1}: {2}.", @age + 1, AGES.size, t(AGES[@age]))
      end

      def now
        @age && $game_switches[4] ? text : nil
      end
    end
  end

  # A mouse that lies still over the window would choose for the player again and again (common event 77 in the
  # puzzles, the main menu's events). The game sees it outside until it is really moved, and again after the
  # next arrow key.
  module Pointer
    class << self
      def at(x, y)
        x = x.to_i
        y = y.to_i
        @rest = nil if @rest == nil or Input.moon_pointer_keys
        @rest ||= [x, y]
        @moved = false if @rest == [x, y]
        @moved = true if (x - @rest[0]).abs > 12 or (y - @rest[1]).abs > 12
        @moved ? [x, y] : [-20, -20]
      end
    end
  end
end

MoonAccess.on_install("the mouse") do
  if defined?(::Mouse)
    module ::Input
      # Asked by the mouse part: is an arrow key down? (dir4 itself may be the walker's)
      def self.moon_pointer_keys
        [Input::UP, Input::DOWN, Input::LEFT, Input::RIGHT].any? { |key| press?(key) }
      end
    end
    module ::Mouse
      class << self
        alias moon_pos pos
        def pos
          at = moon_pos
          at == nil ? nil : MoonAccess::Pointer.at(at[0], at[1])
        end
      end
    end
  end
end
MoonAccess.on_install_last("puzzle keys") do
  module ::Input
    class << self
      alias moon_puzzle_press press?
      def press?(key)
        down = moon_puzzle_press(key)
        return down if ![Input::UP, Input::DOWN, Input::LEFT, Input::RIGHT].include?(key) or !MoonAccess::Puzzle.playing?
        MoonAccess::Puzzle.arrow(key, down)
      end
    end
  end
end
MoonAccess.on_tick("puzzle") { MoonAccess::Puzzle.tick }
MoonAccess.on_tick("links") { MoonAccess::Links.tick }
MoonAccess.on_tick("time line") { MoonAccess::TimeLine.tick }
