# Says that a newer version of the mod is out as soon as the game opens. Our voice program asks GitHub and writes the
# newest version's number to moonaccess/update.txt. When the line was cut off, or the network was slow and somebody is
# talking already, it is said at a quiet moment: on the main menu, or once the player can walk.
module MoonAccess
  module Updates
    extend Words
    FILE = MoonAccess::DIR + "update.txt"
    QUIET = 1.5
    @done = @opened = @told = false
    @frames = 0

    class << self
      def setup
        File.delete(FILE) if File.exist?(FILE)
        Voice.stop # starts the voice program, which asks at once
      rescue SystemCallError
        @done = true
      end

      def newer?(one, than)
        parts = [one, than].collect { |text| (text.split(".") + ["0", "0", "0"])[0, 4].collect { |n| n.to_i } }
        (parts[0] <=> parts[1]) > 0
      end

      def tick
        return if @done or (@frames += 1) % 10 != 0
        if @newest == nil
          return if !File.exist?(FILE)
          @newest = File.open(FILE) { |f| f.read }.strip
          MoonAccess.log("[Updates] installed #{VERSION}, newest #{@newest}")
          return @done = true if !newer?(@newest, VERSION)
        end
        if !@opened
          @opened = true
          return tell if !busy?
        end
        now = Voice.clock
        return @calm = nil if !calm? or now < Voice.busy_until
        @calm ||= now
        return if now - @calm < QUIET
        tell
      end

      def tell
        @done = true
        return if !Settings.on?("updates")
        text = tf("Moon Access {0} is available. To update, run the installer you already have.", @newest)
        Voice.news(text)
        Voice.explains(text, Voice.busy_until) { @done = false } if !@told # once more, no oftener
        @told = true
      end

      # Somebody is talking, or enemies are about: the network was slow, and the player is in the middle of something.
      def busy?
        ($game_temp != nil and $game_temp.message_window_showing) or ($game_map != nil and Dangers.action?)
      end

      def calm?
        case Menus.place
        when "title", "Scene_Title" then true
        when nil then World.control? && !Dangers.action?
        else false
        end
      end
    end
  end
end

MoonAccess::Updates.setup
MoonAccess.on_tick("updates") { MoonAccess::Updates.tick }
