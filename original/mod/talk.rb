# Dialogue. The games use Ccoa's Universal Message System. Window_Message#refresh takes the text of one
# box, turns \codes into control characters and sets who speaks ($game_system.name); after it, @text is
# the whole box, before any letter is drawn. Window_Choice shows answers once the text is written.
module MoonAccess
  module Talk
    extend Words
    # What the message system leaves in the text (its own list, in Window_Message#refresh).
    CODES = [/\001\[[0-9]+\]/, /\007\[.*?\]/, /\010\[[0-9]+\]/, /\011\[[0-9]+\]/, /\013\[[0-9]+\]/,
             /[\014-\017]\[[0-9]+\] */, /[\024\025\027]\[.*?\]/, /\026\[[0-9a-f]+\]/, /[\001-\010\013-\037]/]
    # What talk opens with: quotes and brackets of every language the game has.
    OPENS = [0x22, 0x28, 0x201C, 0x201E, 0xAB, 0x300C, 0x300E, 0xFF02, 0xFF08]
    @line = ""
    @choice = nil
    @by_itself = false

    class << self
      attr_reader :line, :choice

      def plain(text)
        text = MoonAccess.utf8(text.to_s).dup
        for code in CODES
          text.gsub!(code) { "" }
        end
        Voice.clean(text)
      end

      # at: the event the speech bubble points at, 0 the player, -1 nobody.
      def shown(text, who, at)
        by_itself = (text =~ /\011\[[0-9]+\]/) != nil
        # A slip of the first game's: one line has the name written \name[...] and not \nm[...], and shows it as text.
        who = $1 if text =~ /\\name\[(.*?)\]/
        text = plain(text.gsub(/\\name\[.*?\]/) { "" })
        return if text == ""
        who = plain(who)
        who = speaker(at.to_i) if who == "" and OPENS.include?(text.unpack("U")[0]) # a book's text or the game's own messages have no quotes
        cut = skipped?
        @by_itself = by_itself
        @line = who == "" ? text : "#{who}: #{text}"
        # A line the player closed may be cut off by the next one; one that closed by itself is heard out.
        Voice.say(@line, cut)
        Voice.talk_goes_on(@line) if by_itself
      end

      # Nobody's name in the box: whoever the bubble points at.
      def speaker(at)
        return "" if at < 0 or !World.map?
        return t(Names.person($game_player.character_name.to_s) || "") if at == 0
        event = $game_map.events[at]
        event && World.alive?(event) ? t(List.person(event) || "") : ""
      end

      # The last thing spoken is a line of talk or an answer that the player closed.
      def skipped?
        @line != "" and !@by_itself and (Voice.last == @line or Voice.last == @answer)
      end

      # Something that happens between two lines of talk.
      def between(text)
        Voice.aside(text, (!$game_temp.message_window_showing and skipped?))
      end

      def choices(window)
        list = $game_temp.choices
        if !window.active or !window.visible or list == nil or $game_temp.choice_max == 0
          @choice = nil
          return
        end
        return if @choice == window.index
        first = (@choice == nil)
        @choice = window.index
        text = plain(list[@choice])
        text += "." if !Lang.ends?(text)
        text = "#{text} #{of(@choice + 1, $game_temp.choice_max)}#{Moles.hint(@choice)}"
        text = tf("Choose: {0}", text) if first
        @answer = Voice.clean(text)
        Voice.say(text, !first)
      end

      def again
        Voice.say(@line) if @line != ""
      end
    end
  end
end

MoonAccess.on_install("talk") do
  class ::Window_Message
    alias moon_refresh refresh
    def refresh
      moon_refresh
      MoonAccess.guard("talk") { MoonAccess::Talk.shown(@text, $game_system.name, $game_system.message_event) if @show and @text }
    end

    alias moon_message_update update
    def update
      moon_message_update
      MoonAccess.guard("choices") { MoonAccess::Talk.choices(@choice_window) }
    end
  end

  # Two people talking at once: the first box is a window of its own, with its own name.
  class ::Window_Slave
    alias moon_slave_refresh refresh
    def refresh
      moon_slave_refresh
      MoonAccess.guard("talk") { MoonAccess::Talk.shown(@text, @name, @message_event) if @text }
    end
  end
end
