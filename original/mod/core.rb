# Moon Access for the 2011 games: the part that runs inside the game.
#
# It must run on two old engines: mkxp with Ruby 2.1 (To the Moon) and RPG Maker XP's runtime with
# Ruby 1.8.1 (Minisodes 1 and 2). So: no new syntax, and nothing from the standard library.
#
# How it starts: our loader runs this file before the game's own scripts. The game's MAIN script loads
# Data/Actors.rxdata when every class exists, and that is when the hooks go in (MoonAccess.install).
# Nothing of the game is copied or changed on disk.

module MoonAccess
  VERSION = "0.9.1"
  DIR = "moonaccess/"
  MARK = "moon_access" # a file that never exists. Not a symbol: RPG Maker XP's runtime crashes on one here.

  @tests = nil
  @quick = 1
  @installed = false
  @hooks = []
  @last = []
  @ticks = []
  @failed = {}

  class << self
    attr_reader :tests
    attr_accessor :quick # how many times faster than normal a test plays

    # Each part hands in what to do once the game's classes exist, and what to do every frame.
    def on_install(name, &todo)
      @hooks.push([name, todo])
    end

    # The same, but after all the others: it then sees keys as the last one of them left them.
    def on_install_last(name, &todo)
      @last.push([name, todo])
    end

    def on_tick(name, &todo)
      @ticks.push([name, todo])
    end

    # mkxp keeps the hook once it is in, and must never be asked for a file that does not exist: it ends the
    # game with an assertion (its filesystem.cpp). RPG Maker XP's runtime raises an error instead, and there
    # the hook is found again by asking.
    def hooked?
      defined?(MKXP) ? @hooked : (load_data(MARK) rescue nil) == MARK
    end

    def watch_loading
      return if @installed or hooked?
      Kernel.module_eval(%q{
        alias moon_load_data load_data
        def load_data(path)
          return path if path == MoonAccess::MARK
          MoonAccess.install if path == "Data/Actors.rxdata"
          moon_load_data(path)
        end
      })
      @hooked = true
    rescue NameError
      nil # not there yet
    end

    # Called when the game's classes exist, just before its MAIN script starts the game.
    def install
      return if @installed
      @installed = true
      # Which game this is, told by the map it starts on, so a renamed or repackaged copy works too.
      $moon_game = {10 => "main", 1 => "m1", 56 => "m2"}[load_data("Data/System.rxdata").start_map_id]
      for name, todo in @hooks + @last
        guard(name) { todo.call }
      end
      log("installed in #{$moon_game.inspect}, version #{VERSION}, Ruby #{RUBY_VERSION}")
    end

    def tick
      return if !@installed or @ticking
      @ticking = true
      for name, todo in @ticks
        guard(name) { todo.call }
      end
      @ticking = false
    end

    # A frame without the mod's own work, for its settings list.
    def frame
      Graphics.update
    end

    # One part failing must never stop the game, the other parts or the voice.
    # Reset (the F12 key) and leaving the game are not failures, and are not StandardErrors.
    def guard(name)
      yield
    rescue StandardError, ScriptError
      @ticking = false if name == :tick
      text = "#{name}: #{$!.class} #{$!.message} at #{($!.backtrace || [])[0, 3].join(' < ')}"
      n = (@failed[text] = (@failed[text] || 0) + 1)
      log("ERROR " + text) if n == 1
      nil
    end

    def errors
      @failed.size
    end

    def log(text)
      File.open(DIR + "log.txt", "a") { |f| f.puts(Time.now.strftime("%H:%M:%S ") + utf8(text.to_s)) }
    rescue StandardError
      nil
    end

    # The text in the game's data files is UTF-8, but Ruby 2 may not know that; Ruby 1.8 does not care.
    def utf8(text)
      return text if !text.respond_to?(:force_encoding) or text.encoding.to_s == "UTF-8"
      text.dup.force_encoding("UTF-8")
    end

    def cap(text)
      Lang.cap(text)
    end

    def iv(thing, name)
      thing.instance_variable_get(name)
    end

    def start(tests)
      @tests = tests
      File.open(DIR + "log.txt", "w") { |f| f.puts("Moon Access #{VERSION}") }
    end
  end
end

# RPG Maker XP's runtime puts its own load_data in place after this file has run, over our hook. So we look
# again each time a class is made, which the game's scripts do all the time, until the hooks are in.
class Object
  class << self
    def inherited(child)
      super
      MoonAccess.watch_loading
    end
  end
end
MoonAccess.watch_loading

MoonAccess.on_install("frame") do
  module ::Graphics
    class << self
      alias moon_update update
      def update(*args)
        moon_update(*args)
        MoonAccess.tick if !MoonAccess::Settings.open
      end
    end
  end
end
