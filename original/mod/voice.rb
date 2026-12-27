# Speech. The engines cannot both load a speech library, so a small program beside the game does the
# talking (MoonAccessVoice.exe, through Prism). We send it lines: !now, +queued, . to stop.
module MoonAccess
  module Voice
    EXE = 'moonaccess\\voice\\MoonAccessVoice.exe'
    @io = nil
    @last = ""
    @starter = defined?(MKXP) ? nil : Win32API.new("MoonAccessStart", "MoonSay", "p", "i")
    @news = @later = @aside = ""
    @busy_until = @news_until = @talk_until = @aside_until = @explain_until = 0

    class << self
      attr_reader :last, :busy_until # until when what was said so far takes, about

      def clock
        Time.now.to_f
      end

      # Speaks now, cutting off what is being said, or after it.
      def say(text, now = true)
        text = clean(text)
        return if text == ""
        if now
          @aside_until = @talk_until = 0 # cut off by something else: a key, a line of talk, an enemy
          if clock < @explain_until - 1
            @explain_until = 0
            @not_heard.call
          end
        end
        @last = text
        @busy_until = (now ? clock : [@busy_until, clock].max) + Lang.seconds(text)
        MoonAccess.log("[Speech] #{now ? '!' : '+'}#{text}") if MoonAccess.tests
        send((now ? "!" : "+") + text)
      end

      def queue(text)
        say(text, false)
      end

      # What the player must not miss (a memory link, a barrier breaking): after what is being said, and the guide's
      # own directions wait behind it instead of cutting it off. A key the player presses still speaks at once.
      def news(text)
        text = clean(text)
        return if text == ""
        now = clock
        @news = now < @news_until ? "#{@news} #{text}" : text
        @news_until = [@news_until, now].max + Lang.seconds(text) + 0.3
        say(text, false)
      end

      def news?
        clock < @news_until
      end

      # What was just spoken explains something once. Cut off before its end it was not heard, and the block is told,
      # so that it is explained the next time.
      def explains(text, till = nil, &not_heard)
        @explain_until = till || clock + Lang.seconds(text) # till: it was queued
        @not_heard = not_heard
      end

      # An enemy is near, or in the line of fire: heard at once. News it cuts off is kept until the enemies are gone
      # (quiet), and what the player still has to know follows it.
      def warn(text, again = "")
        if news?
          @later = @later == "" ? @news : "#{@later} #{@news}"
          @news_until = 0
        end
        say(text)
        say(again, false) if again != ""
      end

      def later(text)
        @later = @later == "" ? text : "#{@later} #{text}"
      end

      # No enemy is near: news that was put off is read now.
      def quiet
        return if @later == ""
        text = @later
        @later = ""
        news(text)
      end

      # A line of talk that closes by itself was just queued: no key of the player's ends it, so the guide waits for it too.
      def talk_goes_on(text)
        @talk_until = [@talk_until, clock].max + Lang.seconds(text)
      end

      # A description of a scene or picture. A direction of the guide goes first, but then it is said again, once.
      def aside(text, now = false)
        text = clean(text)
        return if text == ""
        from = now ? clock : [@aside_until, clock].max
        say(text, now)
        @aside = text
        @aside_until = from + Lang.seconds(text)
      end

      # The guide's own directions, spoken as the player walks: news and talk that closes by itself are read to their
      # end first. An urgent one, between enemies, goes before news too, and the news follows it.
      def direction(text, urgent = false)
        now = clock
        news = news?
        cuts = (urgent or !(news or now < @talk_until))
        again = cuts && !urgent && now < @aside_until - 0.5 ? @aside : ""
        say(text, cuts)
        say(again, false) if again != ""
        if urgent and news
          @news_until = 0
          news(@news)
        end
      end

      def stop
        send(".")
      end

      def clean(text)
        words(join(MoonAccess.utf8(text.to_s)).gsub(/[\r\n\t]+/, " ")).gsub(/ +/, " ").strip
      end

      # Chinese and Japanese are written without spaces: a line broken in the middle of a sentence is one word again.
      def join(text)
        return text if text.index("\n") == nil
        chars = text.unpack("U*")
        keep = []
        chars.each_index do |i|
          keep.push(chars[i]) if chars[i] != 10 or !(i > 0 and wide?(chars[i - 1]) and wide?(chars[i + 1]))
        end
        MoonAccess.utf8(keep.pack("U*"))
      end

      def wide?(c)
        c != nil and (c.between?(0x3001, 0x30FF) or c.between?(0x3400, 0x9FFF) or c.between?(0xFF00, 0xFFEF))
      end

      # <M>, <Enter>, <press F> and so on: what the key is called on the player's keyboard, in their language.
      def words(text)
        return text if text.index("<") == nil
        text.gsub(/<([A-Za-z ]+)>/) { MoonAccess.utf8(word($1)) }
      end

      def word(name)
        case name
        when "Enter", "Space", "Escape" then Lang.t(name)
        when "Menu" then Lang.t("Escape")
        when "arrows" then Lang.t("the arrow keys")
        when "shoot" then Lang.tf("Press {0}, {1}, {2} and {3} on the keyboard", Keys.at("w"), Keys.at("a"), Keys.at("s"), Keys.at("d"))
        when "previous" then Keys.sign("comma")
        when "next" then Keys.sign("period")
        when "first" then Keys.sign("left bracket")
        when "last" then Keys.sign("right bracket")
        when "End" then Lang.cap(Keys.word("next kind"))
        when "press End" then Lang.tf("Press {0}", Keys.word("next kind"))
        when "press PageDown" then Lang.tf("Press {0}", Keys.word("next"))
        when /\Apress ([A-Z])\z/ then Lang.tf("Press {0}", $1)
        else name
        end
      end

      private

      def send(line)
        2.times do
          begin
            # RPG Maker XP's Ruby cannot start a program and write to it; our starter library does it.
            return if @starter and @starter.call(line + "\n") != 0
            @io = open_voice if @io == nil
            @io.write(line + "\n")
            @io.flush
            return
          rescue StandardError
            MoonAccess.log("voice lost: #{$!.class} #{$!.message}")
            @io = nil
          end
        end
      end

      def open_voice
        # -parent: the program ends with the game; it cannot see our end of the pipe close.
        IO.popen('"' + EXE + '" -parent ' + Process.pid.to_s + (MoonAccess.tests ? ' -log moonaccess\\spoken.txt' : ''), "w")
      end
    end
  end
end
