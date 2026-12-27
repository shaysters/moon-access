# The typed answer (first game: the bookstore asks for an animal). The game shows a grid of letters there and
# moves a cursor over it. By ear it is quicker to type: every letter is said, Enter gives the answer. With a
# controller, or the arrow keys, up and down choose a letter, right adds it and left takes the last one away.
module MoonAccess
  module Typing
    extend Words
    LETTERS = "ABCDEFGHIJKLMNOPQRSTUVWXYZ"
    BACKSPACE = [42, 0x08]
    @down = {}

    class << self
      attr_reader :box
      attr_accessor :fake # letters typed by the test

      def begin_with(box)
        @box = box
        @letter = nil
        @quiet = 0
        # A key still held from the talk before this is not typed.
        Keys.read
        (0...26).each { |i| @down[i] = Keys.held?(code(i)) }
        @down[:back] = Keys.held?(BACKSPACE)
        Voice.say(tf("Type your answer, up to {0} letters, then press Enter.", $game_temp.name_max_char) + " " + t("Or choose letters: up and down choose, right adds, left takes the last one away."))
      end

      def code(i)
        Keys.letter(i)
      end

      def text
        @box.name.to_s
      end

      def add(letter)
        if @box.index >= $game_temp.name_max_char
          $game_system.se_play($data_system.buzzer_se)
          return Voice.say(tf("Full: {0}.", text))
        end
        @box.add(letter)
        true
      end

      def back
        if text == ""
          Voice.say(t("Empty."))
        else
          @box.back
          Voice.say(text == "" ? t("Empty.") : "#{text}.")
        end
      end

      # One frame. True when the answer is given.
      def update
        Keys.read
        held = false
        for i in 0...26
          now = Keys.held?(code(i))
          held ||= now
          Voice.say(LETTERS[i, 1]) if now and !@down[i] and add(LETTERS[i, 1]) == true
          @down[i] = now
        end
        if @fake and @fake != ""
          Voice.say(@fake[0, 1]) if add(@fake[0, 1]) == true
          @fake = @fake[1, @fake.size]
          return false
        end
        now = Keys.held?(BACKSPACE)
        back if now and !@down[:back]
        @down[:back] = now
        # Many letters are also buttons of the game (C confirms, X goes back): while one is down they only type.
        @quiet = held ? 2 : [@quiet - 1, 0].max
        return false if @quiet > 0
        if Input.repeat?(Input::DOWN) or Input.repeat?(Input::UP)
          step = Input.repeat?(Input::DOWN) ? 1 : 25
          @letter = @letter ? (@letter + step) % 26 : 0
          Voice.say(LETTERS[@letter, 1])
        elsif Input.trigger?(Input::RIGHT)
          if @letter == nil
            Voice.say(t("Choose a letter with up and down first."))
          elsif add(LETTERS[@letter, 1]) == true
            Voice.say(tf("{0} added. {1}.", LETTERS[@letter, 1], text))
          end
        elsif Input.trigger?(Input::LEFT) or Input.trigger?(Input::B)
          back
        elsif Input.trigger?(Input::C)
          if text == ""
            $game_system.se_play($data_system.buzzer_se)
            Voice.say(t("Empty."))
          else
            Voice.say(tf("Answer: {0}.", text))
            return true
          end
        end
        false
      end

      def done
        @box = nil
      end
    end
  end
end

MoonAccess.on_install("typing") do
  if Object.const_defined?(:Scene_Name)
    class ::Scene_Name
      alias moon_typing_update update
      def update
        ready = MoonAccess.guard("typing") do
          MoonAccess::Typing.begin_with(@edit_window) if MoonAccess::Typing.box != @edit_window
          @edit_window.update
          MoonAccess::Typing.update ? :answer : :typing
        end
        return moon_typing_update if ready == nil # the game's own grid still works
        return if ready == :typing
        # As the game does when OK is chosen.
        @actor.name = @edit_window.name
        $ttm_string = @edit_window.name
        $game_system.se_play($data_system.decision_se)
        MoonAccess::Typing.done
        $scene = Scene_Map.new
      end
    end
  end
end
