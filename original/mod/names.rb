# Names and descriptions. The files in moonaccess/names are the ones the remaster's mod uses (same maps, same
# events, same drawings; checked with cmp.py), and old_*.txt holds what only the 2011 games need.
module MoonAccess
  module Names
    extend Words
    KINDS = {"person" => :person, "exit" => :exit, "thing" => :thing, "story" => :story, "hidden" => :hidden}
    @maps = {}
    @events = {}
    @always = {}
    @spots = {}
    @away = {}
    @gone = {} # "gone MAP EV/PAGE": nothing to see there, and pressing does nothing
    @scenes = {}
    @cues = {}
    @pictures = {}
    @looks = {}
    @poses = {}
    @who = {}

    class << self
      attr_reader :pictures

      def load
        game = {"main" => "main", "m1" => "minisode1", "m2" => "minisode2"}[$moon_game]
        return if game == nil
        lines(game) { |line| place(line) }
        lines("old_" + game) { |line| place(line) }
        lines("old_cues_" + game) { |line| place(line) }
        lines("pictures") { |line| picture(line) }
        lines("old_pictures") { |line| picture(line) }
        lines("people") { |line| look(line) }
        MoonAccess.log("names: #{@maps.size} maps, #{@events.size} events, #{@pictures.size} pictures, #{@looks.size} figures, #{@cues.size} cues")
      end

      def lines(name)
        path = MoonAccess::DIR + "names/#{name}.txt"
        return if !File.exist?(path)
        text = MoonAccess.utf8(File.open(path, "rb") { |f| f.read })
        number = 0
        for line in text.split("\n")
          number += 1
          line = line.strip
          next if line == "" or line[0, 1] == "#"
          begin
            yield(line)
          rescue StandardError
            MoonAccess.log("ERROR names #{name}.txt line #{number}: #{$!.message}")
          end
        end
      end

      def pair(text)
        x, y = text.split(",")
        [x.to_i, y.to_i]
      end

      def place(line)
        words = line.split(" ", 5)
        case words[0]
        when "map"
          @maps[words[1].to_i] = line.split(" ", 3)[2]
        when "spot"
          event, page = words[2].split("/")
          (@spots[words[1].to_i] ||= []).push([event.to_i, page.to_i, pair(words[3]), words[4]])
        when "away"
          @away[[words[1].to_i, words[2].to_i, pair(words[3])]] = true
        when "gone"
          event, page = words[2].split("/")
          @gone[[words[1].to_i, event.to_i, page.to_i]] = true
        when "scene"
          text = line.split(" ", 3)[2]
          event = -1
          if text[0, 1] == "@"
            event = text[1, 9].to_i
            text = text.split(" ", 2)[1]
          end
          (@scenes[words[1].to_i] ||= []).push([event, text])
        when "cue"
          nil # numbered for the remaster; the 2011 numbers are in the oldcue lines (tools/cues.py)
        when "oldcue"
          event, page = words[2].split("/")
          @cues[[words[1].to_i, event.to_i, page.to_i, words[3].to_i]] = words[4]
        else
          map, events, kind, name = line.split(" ", 4)
          always = kind[-1, 1] == "!"
          kind = KINDS[kind.sub("!", "")]
          raise "no such kind" if kind == nil
          for event in events.split(",")
            @events[[map.to_i, event.to_i]] = [kind, name || ""]
            @always[[map.to_i, event.to_i]] = true if always
          end
        end
      end

      def picture(line)
        at = line.index("=")
        return if at == nil
        @pictures[line[0, at].strip.downcase] = line[at + 1, line.size].strip
      end

      def look(line)
        at = line.index(" = ")
        return if at == nil
        name = line[0, at].strip
        text = line[at + 3, line.size].strip
        who = name.index(" is ")
        if who
          cell = name[0, who].strip
          @who[cell.sub("*", "").strip.downcase] = name[who + 4, name.size].strip
          name = cell
        end
        if name[0, 1] == "*"
          name = name[1, name.size].strip
          @poses[name.split("@")[0].strip.downcase] = true
        end
        @looks[name.downcase] = text
      end

      def map(id)
        @maps[id] && t(@maps[id])
      end

      def event(map, id)
        @events[[map, id]]
      end

      def always?(map, id)
        @always[[map, id]]
      end

      def spots(map)
        @spots[map] || []
      end

      def away?(map, id, at)
        @away[[map, id, at]]
      end

      def gone?(map, id, page)
        @gone[[map, id, page]]
      end

      def scenes(map)
        @scenes[map] || []
      end

      def cue(map, event, page, number)
        @cues[[map, event, page, number]]
      end

      def cues?
        !@cues.empty?
      end

      # One drawing of a sheet, as people.txt writes it: "sheet @down 2".
      def cell(event)
        row = {2 => "down", 4 => "left", 6 => "right", 8 => "up"}[event.direction]
        "#{event.character_name.strip.downcase} @#{row} #{event.pattern}"
      end

      def who(event)
        @who[cell(event)]
      end

      def looks(event)
        name = event.character_name.strip.downcase
        text = @looks[cell(event)] || @looks[name]
        return "" if name == "" or text == nil
        (@poses[name] ? "" : World.facing(event.direction) + " ") + t(text)
      end

      # The names a drawing gives by itself. First match wins, so the longer beginnings come first.
      PEOPLE = [["john 2 - teen - chair", "Someone sitting"], ["river 5 - old - poses", "Someone sitting"],
                ["river 5 - old - bed", "Someone"], ["static priest", "Someone"], ["john 1 - boy sit", "Child sitting"],
                ["john 1 boy sit", "Child sitting"], ["dr watts - edge", "Someone"], ["lily - blanket", "Someone"],
                ["dinner sit", "Someone sitting"], ["dr rosalene - zombie", "Zombie Dr. Rosalene"],
                ["silly eva", "Zombie Dr. Rosalene"], ["doc roxanne winters", "Dr. Roxanne Winters"],
                ["doc robert lin", "Dr. Robert Lin"], ["doc taima mcmillan", "Dr. Taima McMillan"],
                ["doc willis mcmillan", "Dr. Willis McMillan"], ["doc logan boswell", "Dr. Logan Boswell"],
                ["doc eddie doyle", "Dr. Eddie Doyle"], ["doc lisa vazquez", "Dr. Lisa Vazquez"],
                ["aaron jones", "Aaron Jones"], ["jamie jones", "Jamie Jones"], ["traci r. jones", "Traci Jones"],
                ["tommy", "Tommy"], ["sarah", "Sarah"], ["dr rosalene", "Dr. Rosalene"], ["dr watts", "Dr. Watts"],
                ["dr. rosalene", "Dr. Rosalene"], ["dr. watts", "Dr. Watts"], ["rrr dr watts", "Dr. Watts"],
                ["rrr dr rosalene", "Dr. Rosalene"], ["horse run - john", "John on a horse"], ["horse - john", "John on a horse"],
                ["horse run - river", "River on a horse"], ["horse - river", "River on a horse"],
                ["horse run - watts", "Dr. Watts on a horse"], ["static horse walk", "Faceless rider"],
                ["static doctor", "Faceless doctor"], ["doctor", "Doctor"], ["lily", "Lily"],
                ["children piano", "Children at the piano"], ["john 1", "Boy"], ["john 2", "John, as a teenager"],
                ["john 3", "John, as a young man"], ["john 4", "John, middle-aged"], ["john 5", "John, older"],
                ["john 6", "John, very old"], ["joey 1", "Boy"], ["joey 2", "Teenage boy"], ["joey", "Man"],
                ["river 1", "Girl"], ["river 2", "Teenage girl"], ["river", "River"], ["static nicolas", "Nicolas"],
                ["static isabelle", "Isabelle"], ["static teen girl", "Faceless girl"], ["static boy", "Faceless boy"],
                ["static woman", "Faceless woman"], ["static j-mother", "Woman"], ["static man", "Faceless man"],
                ["boy", "Boy"], ["girl", "Girl"]]
      OBJECTS = [["roadkill", "Dead squirrel"], ["168-small10", "Squirrel"], ["186-bulletin", "Sign"], ["182-rock", "Boulder"],
                 ["183-rock", "Boulder"], ["soccer ball", "Soccer ball"], ["porte", "Door"], ["170-door", "Door"],
                 ["171-door", "Door"], ["door steel", "Steel door"], ["cinema doors", "Cinema door"], ["elevt", "Elevator"],
                 ["memory editor", "Memory machine"], ["light (x4size)", "Glowing light"], ["0transdoor", "Door"], ["silly blocks", "Block"]]

      def person(graphic)
        match(PEOPLE, graphic)
      end

      def object(graphic)
        match(OBJECTS, graphic)
      end

      def match(table, graphic)
        return nil if graphic == ""
        graphic = graphic.downcase
        found = table.find { |start, name| graphic[0, start.size] == start }
        found ? found[1] : nil
      end
    end
  end
end

MoonAccess.on_install("names") { MoonAccess::Names.load }
