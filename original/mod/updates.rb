# Says once per start that a newer version of the mod is out. Our voice program asks GitHub and writes the newest version's
# number to moonaccess/update.txt; it is said at a quiet moment: on the main menu, or once the player can walk.
module MoonAccess
  module Updates
    extend Words
    FILE = MoonAccess::DIR + "update.txt"
    QUIET = 1.5
    @done = false
    @frames = 0

    class << self
      def setup
        File.delete(FILE) if File.exist?(FILE)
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
        now = Voice.clock
        return @calm = nil if !calm? or now < Voice.busy_until
        @calm ||= now
        return if now - @calm < QUIET
        @done = true
        Voice.news(tf("Moon Access {0} is available. Run the installer again to update.", @newest)) if Settings.on?("updates")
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
