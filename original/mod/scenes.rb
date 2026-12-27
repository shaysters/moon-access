# Pictures, places and scenes, described. The words are in moonaccess/names.
module MoonAccess
  # A picture is said once it has stayed up a moment and can be seen; one that is erased, replaced or still
  # transparent by then waits, and is never said when it is not seen.
  module Pictures
    SILENT = ["t moonshadow - begin", "t moonshadow - load", "t moonshadow - exit", "t light - begin", "t light - load",
              "t light - exit", "t f7", "t bg - blue"]
    @waiting = []
    @said = {}
    @links = {}

    class << self
      # The next memory: its links are new again.
      def new_links
        @links = {}
      end

      def shown(picture)
        name = picture.name.to_s.strip.downcase
        return if name == "" or SILENT.include?(name)
        text = Names.pictures["#{name}@#{picture.number}"] || Names.pictures[name]
        if text == nil
          MoonAccess.log("[Pictures] no words for '#{name}'") if MoonAccess.tests
          return
        end
        return if text == "" or !Settings.on?("pictures")
        @waiting.reject! { |one| one[0].equal?(picture) }
        flash = text[0, 1] == "!"
        now = Time.now
        @waiting.push([picture, picture.name, flash ? now : now + 0.2, now + 30, flash ? text[1, text.size].strip : text, name])
      end

      def tick
        return if @waiting.empty?
        now = Time.now
        for one in @waiting.dup
          picture, name, from, last, text, key = one
          gone = (picture.name != name or now > last or !$game_screen.pictures.any? { |shown| shown.equal?(picture) })
          next if !gone and (now < from or picture.opacity < 64)
          @waiting.delete(one)
          next if gone or (@said[key] and now - @said[key] < 5)
          # The game may draw every link it has again with each new one (map 29, the horses).
          next if @links[key]
          @links[key] = true if key[0, 11] == "memcol_orb-"
          @said[key] = now
          Voice.news(words(text))
        end
      end

      # A few pictures show a line of the game's own talk, which is read from the game, in its language.
      def words(text)
        return Lang.t(text) if text[0, 6] != "<line "
        text.scan(/<line (\d+) (\d+) (\d+) (\d+)>/).collect do |place|
          map, event, page, number = place.collect { |one| one.to_i }
          at = -1
          said = ""
          for command in load_data(sprintf("Data/Map%03d.rxdata", map)).events[event].pages[page - 1].list
            at += 1 if command.code == 101
            said += command.parameters[0].to_s + "\n" if command.code == 401 and at == number
          end
          Talk.plain(said.gsub(/\\[A-Za-z]+\[[^\]]*\]|\\[^A-Za-z0-9\s]/) { "" }) # its codes for pauses and colours
        end.join(" ")
      end
    end
  end

  # Where the player comes to, and scenes nobody walks in.
  module Places
    class << self
      def tick
        return @map = nil if !World.map?
        if @map != $game_map.map_id
          @map = $game_map.map_id
          @waiting = Names.scenes(@map).dup
          @named = false
        end
        if !@named and World.control?
          @named = true
          name = Names.map(@map)
          if name and name != @place and Settings.on?("places")
            Voice.queue(name + ".")
            Dangers.let_speak(name)
          end
          @place = name
        end
        return if @waiting.empty? or !Settings.on?("scenes") or dark?
        for scene in @waiting.dup
          event, text = scene
          if event > 0
            figure = $game_map.events[event]
            next if figure == nil or !World.alive?(figure) or World.graphic(figure) == "" or !List.in_view?(figure)
          end
          @waiting.delete(scene)
          Voice.queue(Lang.t(text))
        end
      end

      def dark?
        tone = $game_screen.tone
        $game_temp.transition_processing or (tone.red < -178 and tone.green < -178 and tone.blue < -178)
      end
    end
  end

  # What happens in a scene, said when its command starts: an "oldcue" line names map, event, page and the
  # number of the command.
  module Cues
    @said = {}

    class << self
      def command(event, map, list, index)
        return if event == nil or event <= 0 or map != $game_map.map_id
        thing = $game_map.events[event]
        return if thing == nil
        page = World.page_number(thing)
        # A page can change while its own commands still run.
        if page < 0 or !World.commands(thing).equal?(list)
          pages = MoonAccess.iv(thing, :@event).pages
          page = nil
          pages.each_index { |i| page = i if pages[i].list.equal?(list) }
          return if page == nil
        end
        text = Names.cue(map, event, page, index)
        return if text == nil or !Settings.on?("scenes")
        now = Time.now
        key = [map, event, page, index]
        return if @said[key] and now - @said[key] < 20
        @said[key] = now
        text = Lang.t(text)
        Talk.between(text)
        Dangers.let_speak(text) # a scene in the arcade levels can end before its description does
      end
    end
  end
end

MoonAccess.on_install("scenes") do
  class ::Game_Picture
    alias moon_show show
    def show(*args)
      moon_show(*args)
      MoonAccess.guard("pictures") { MoonAccess::Pictures.shown(self) }
    end
  end
  if MoonAccess::Names.cues?
    class ::Interpreter
      alias moon_execute_command execute_command
      def execute_command
        MoonAccess.guard("cues") { MoonAccess::Cues.command(@event_id, @map_id, @list, @index) } if @list
        moon_execute_command
      end
    end
  end
end
MoonAccess.on_tick("pictures") { MoonAccess::Pictures.tick }
MoonAccess.on_tick("places") { MoonAccess::Places.tick }
