# What the map holds for the player, and the list to walk through it: people, exits, things and story
# triggers, each with where it is and how far to walk.
module MoonAccess
  # One line of the list. tile: where it is. stand: where to stand to use it. steps: -1 = no way there.
  class Entry
    attr_accessor :kind, :name, :events, :tile, :stand, :steps, :silent, :spot, :rides, :square

    def initialize(kind, name, event, tile)
      @kind = kind
      @name = name
      @events = [event]
      @tile = @stand = tile
      @steps = -1
      @silent = false
      @spot = nil
    end

    def event
      @events[0]
    end

    def id
      [@events[0].id, @spot]
    end

    def watch_only?
      @silent and @steps < 0
    end
  end

  module Info
    extend Words
    # Stepping on it gives a memory link: which switch each one ends in, by the names the game gives them.
    LINKS = {"*GOT* BLUE" => "*GOT* BLUE", "---TAKE BLUE" => "*GOT* BLUE", "GREEN" => "GREEN",
             "YELLOW" => "YELLOW", "RED" => "RED", "PURPLE" => "PURPLE"}

    class << self
      # [kind, name], or nil when the player has no use for the event now.
      def classify(event)
        return nil if !World.alive?(event) or Dangers.all[event.id] != nil or event.name == "qwm" # a zombie, also while a plant has stunned it
        return nil if event.name.to_s =~ /\\cat_actor/ # people who follow the player
        map = $game_map.map_id
        return nil if Names.away?(map, event.id, [event.x, event.y]) or Names.gone?(map, event.id, World.page_number(event))
        graphic = World.graphic(event)
        arrow = graphic.downcase[0, 16] == "direction arrows"
        action = event.trigger == 0
        touch = World.touch?(event)
        any, leaves, tells, fog = World.read(event)
        usable = any && (action || (touch && (leaves || tells)))
        known = Names.event(map, event.id)
        if known
          kind, name = known
          seen = kind == :person && graphic != ""
          return nil if kind == :hidden or !(usable or arrow or seen or (any and touch) or Names.always?(map, event.id))
          return [kind, ways(name)]
        end
        if arrow and touch and Pushes.moves?(event) and Pushes.quiet?(event) and Pushes.jump?(event)
          return [:thing, k("Gap to jump over")]
        end
        return [:thing, k("Gap to jump over")] if arrow and action and usable and Pushes.jump?(event)
        return [:exit, World.path_name(event.direction)] if arrow
        person = Names.person(graphic)
        return [:person, person] if person
        if touch and graphic == ""
          gives = link(event)
          return nil if gives == false
          return [:thing, k("Memory link spot")] if gives
        end
        if !usable and any and touch and graphic == "" and starts_scene?(event)
          return [:story, k("Story trigger")]
        end
        return nil if !usable
        object = Names.object(graphic)
        return [:exit, object || k("Way out")] if leaves
        if action
          light = fog && event.character_name.to_s.strip.downcase == "c_powder"
          return [:thing, object || (light ? k("Light switch") : k("Something to examine"))]
        end
        object ? [:thing, object] : [:story, k("Story trigger")]
      end

      def ways(name)
        d = {"Path up" => 8, "Path down" => 2, "Path left" => 4, "Path right" => 6}[name]
        d ? World.path_name(d) : name
      end

      # true: gives a link the player does not have. false: does nothing but links, all got. nil: no link spot.
      def link(event)
        any = other = false
        for c in World.commands(event)
          next if c.code != 121
          for id in c.parameters[0]..c.parameters[1]
            got = LINKS[World.switch_name(id)]
            if got == nil
              other = true
              next
            end
            any = true
            return true if !$game_switches[$data_system.switches.index(got) || id]
          end
        end
        any && !other ? false : nil
      end

      # An empty square whose page takes control away, moves the view, or sets what a running page waits for.
      def starts_scene?(event)
        sets = []
        for c in World.commands(event)
          return true if c.code == 203
          next if c.code != 121
          on = (c.parameters[2] == 0)
          for id in c.parameters[0]..c.parameters[1]
            return true if id == 11 and on and !$game_switches[11]
            sets.push(id) if ($game_switches[id] ? true : false) != on and World.switch_name(id) != "LIGHT VERT ACTIV"
          end
        end
        return false if sets.empty?
        for other in $game_map.events.values
          next if other.equal?(event)
          pages = MoonAccess.iv(other, :@event).pages
          now = World.alive?(other) ? World.page_number(other) : -1
          pages.each_index do |i|
            page = pages[i]
            next if i <= now or ![3, 4].include?(page.trigger) or !noticeable?(page.list)
            c = page.condition
            return true if (c.switch1_valid and sets.include?(c.switch1_id)) or (c.switch2_valid and sets.include?(c.switch2_id))
          end
        end
        false
      end

      # More than tidying up: many pages only erase themselves or turn a figure round.
      def noticeable?(list)
        list.any? do |c|
          next false if World::NOTHING.include?(c.code) or c.code == 106 or c.code == 116
          next false if c.code == 209 and c.parameters[1].list.all? { |m| m.code == 0 or m.code.between?(15, 26) }
          true
        end
      end

      # What the page says, so two neighbours that say different things stay two things.
      def says(event)
        text = ""
        World.commands(event).each { |c| text += c.parameters[0].to_s if c.code == 101 or c.code == 401 }
        text
      end

      # Some pages first ask which way the player faces: [the only way that works, the way that does not].
      def facing(event)
        list = World.commands(event).select { |c| ![108, 408].include?(c.code) }
        c = list[0]
        return [nil, nil] if c == nil or c.code != 111 or c.parameters[0] != 6 or c.parameters[1] != -1
        empty = list[1] == nil || [0, 115, 411, 412].include?(list[1].code)
        empty ? [nil, c.parameters[2]] : [c.parameters[2], nil]
      end
    end
  end

  # People who gallop round a fixed loop and act when they touch the player (the horse ride, map 29). Nobody can
  # catch them, but they pass through the player: so the place to go is a square of the loop, to wait there.
  module Riders
    @loops = {}
    @rounds = {} # frames one round takes

    class << self
      # The squares of its loop in the order it comes to them, or nil.
      def loop_of(event)
        route = MoonAccess.iv(event, :@move_route)
        return nil if event.trigger != 2 or !event.through or MoonAccess.iv(event, :@move_type) != 3 or route == nil or !route.repeat
        key = [$game_map.map_id, event.id, World.page_number(event)]
        return @loops[key] if @loops.has_key?(key)
        twin = event.dup
        twin.extend(Dangers::Quiet)
        line = [[twin.x, twin.y]]
        seen = {}
        6000.times do |frame|
          Dangers::WALK.bind(twin).call
          at = [twin.x, twin.y]
          next if at == line[-1]
          turn = [at, MoonAccess.iv(twin, :@move_route_index)]
          if seen[turn]
            @rounds[key] = frame - seen[turn]
            break
          end
          seen[turn] = frame
          line.push(at)
        end
        line.pop if line.size > 1 and line[-1] == line[0]
        @loops[key] = line.uniq.size > 2 ? line : nil
      end

      # How long it can take until it comes by, in seconds, or 0.
      def round(event)
        return 0 if loop_of(event) == nil
        (@rounds[[$game_map.map_id, event.id, World.page_number(event)]] || 0) / 40.0
      end

      def square(entry, routes)
        line = loop_of(entry.event)
        return nil if line == nil
        return entry.stand if entry.rides and routes.reaches?(entry.stand)
        line.select { |at| routes.reaches?(at) }.sort_by { |at| [routes.cost[at], at] }[0]
      end

      # The first game stops everybody more than 20 columns or 15 rows from the player (its script 108), and a
      # rider who stopped there never came round again. These keep riding.
      def keep_riding
        for event in $game_map.events.values
          event.inrange_map = 1 if event.trigger == 2 and event.through and event.inrange_map != 1 and loop_of(event)
        end
      end
    end
  end

  module List
    extend Words
    KINDS = [[k("Everything"), nil], [k("People"), :person], [k("Exits"), :exit], [k("Things"), :thing], [k("Story triggers"), :story]]
    @kind = 0
    @chosen = nil
    @map = nil

    class << self
      # Everything worth listing now, nearest first, things with no way there last.
      def build(start = World.here, facing = $game_player.direction)
        routes = Routes.new(start, facing)
        exits = World.exit_lines
        all = []
        for event in World.events
          kind, name = Info.classify(event)
          next if kind == nil or !$game_map.valid?(event.x, event.y)
          entry = Entry.new(kind, name, event, [event.x, event.y])
          entry.silent = (kind == :person and !use?(event) and Riders.loop_of(event) == nil)
          follow_arrow(entry, exits, routes) if kind == :exit and World.graphic(event).downcase[0, 16] == "direction arrows"
          find_stand(entry, routes)
          says = kind == :person ? "" : Info.says(event)
          same = kind == :person ? nil : all.find do |one|
            one.kind == kind and one.name == name and
              one.events.any? { |e| (e.x - event.x).abs + (e.y - event.y).abs == 1 } and
              (says == "" or Info.says(one.event) == "" or Info.says(one.event) == says)
          end
          if same == nil
            all.push(entry)
            next
          end
          same.events.push(event)
          if entry.steps >= 0 and (same.steps < 0 or entry.steps < same.steps)
            same.tile = entry.tile
            same.stand = entry.stand
            same.steps = entry.steps
          end
        end
        for id, page, tile, name in Names.spots($game_map.map_id)
          event = $game_map.events[id]
          next if event == nil or !World.alive?(event) or World.page_number(event) != page
          entry = Entry.new(:story, name, event, tile)
          entry.spot = page
          find_stand(entry, routes)
          all.push(entry)
        end
        all = all.select { |one| one.watch_only? ? in_view?(one.event) : !(one.silent and rim?(one.tile)) }
        all.sort_by { |one| [one.silent ? 1 : 0, one.steps < 0 ? 1 : 0, one.steps, (one.tile[0] - start[0]).abs + (one.tile[1] - start[1]).abs, one.event.id] }
      end

      def use?(event)
        event.trigger != nil and event.trigger < 3 and World.read(event)[0]
      end

      def rim?(tile)
        tile[0] <= 0 or tile[1] <= 0 or tile[0] >= $game_map.width - 1 or tile[1] >= $game_map.height - 1
      end

      def in_view?(event)
        event.opacity > 38 and !event.transparent and event.screen_x.between?(0, 640) and event.screen_y.between?(0, 480)
      end

      # An arrow only points the way; the map is left at a row or column further on.
      def follow_arrow(entry, exits, routes)
        event = entry.event
        return if World.commands(event).any? { |c| c.code == 201 }
        d = event.direction
        best = nil
        for tile in routes.tiles
          ahead = (tile[0] - event.x) * World::DX[d] + (tile[1] - event.y) * World::DY[d]
          next if ahead <= 0 or !exits.any? { |line| World.past?(line, tile) and !World.past?(line, [event.x, event.y]) }
          far = [(tile[0] - event.x).abs + (tile[1] - event.y).abs, routes.cost[tile]]
          best = [far, tile] if best == nil or (far <=> best[0]) < 0
        end
        entry.tile = best[1] if best
      end

      # Where the game lets the player use it. On it, when it lies open on the floor
      # (check_event_trigger_here); else in front of it, also across a counter (check_event_trigger_there).
      def find_stand(entry, routes)
        if entry.square # a safe square, with nothing on it
          entry.stand = entry.tile
          entry.steps = routes.steps(entry.tile)
          return
        end
        square = entry.kind == :person ? Riders.square(entry, routes) : nil
        entry.rides = (square != nil)
        entry.stand = square || entry.tile
        entry.steps = routes.steps(entry.stand)
        return if entry.steps >= 0
        event = entry.event
        carries = Pushes.all[entry.tile] # nobody can stay on such a square: the way ends beside it, then one step into it
        carries = nil if carries and !carries.over_trigger?
        return if !carries and (entry.spot or (use?(event) and event.over_trigger? and entry.tile == [event.x, event.y]))
        must, never = Info.facing(event)
        best = nil
        for d in World::DIRS
          beside = World.step(entry.tile, d)
          next if (must && 10 - d != must) || (never && 10 - d == never)
          next if carries and !World.open?(beside, 10 - d)
          spots = [beside]
          spots.push(World.step(beside, d)) if !World.touch?(event) and $game_map.valid?(beside[0], beside[1]) and $game_map.counter?(beside[0], beside[1])
          for tile in spots
            cost = routes.cost[tile]
            next if cost == nil or (best and best <= cost)
            best = cost
            entry.stand = tile
            entry.steps = routes.steps(tile)
          end
        end
      end

      # ---- Words ----

      def describe(entry, looks = false)
        where = World.offset(World.here, entry.tile)
        reach = if entry.watch_only? then t("Out of reach, you can only look.")
                elsif entry.steps < 0 then t("No way there from here.")
                elsif entry.steps == 0 then entry.stand == entry.tile ? t("You are on it.") : t("Next to you.")
                else Guide.count(entry.steps)
                end
        name = entry.silent && !entry.watch_only? ? tf("{0}, nothing to say", t(entry.name)) : t(entry.name)
        look = entry.kind == :person && (looks || entry.watch_only?) ? " " + Names.looks(entry.event) : ""
        "#{name}. #{where == '' ? '' : where + '. '}#{reach}#{look}"
      end

      def of_kind(all)
        kind = KINDS[@kind][1]
        kind ? all.select { |one| one.kind == kind } : all.select { |one| one.kind != :story and !one.silent }
      end

      def chosen
        build.find { |one| one.id == @chosen or one.events.any? { |e| [e.id, one.spot] == @chosen } }
      end

      def choose(entry)
        @chosen = entry.id
      end

      def nothing
        t("Nothing chosen. <press PageDown> to look around.")
      end

      # Ways that open only once a scene has played.
      def hint
        n = build.select { |one| one.kind == :story and one.steps >= 0 }.size
        return "" if n == 0
        tn(n, " A story trigger may open the way. The list has one, under Story triggers.", " A story trigger may open the way. The list has {0}, under Story triggers.", n)
      end

      # ---- Keys ----

      def key(name)
        if @map != $game_map.map_id
          @map = $game_map.map_id
          @chosen = nil
          @kind = 0
        end
        case name
        when "next" then move(1)
        when "previous" then move(-1)
        when "next kind" then move_kind(1)
        when "previous kind" then move_kind(-1)
        when "k"
          entry = chosen
          Voice.say(entry ? describe(entry, true) : nothing)
        when "c" then Voice.say(where)
        when "n"
          return Guide.again if Guide.on
          entry = chosen
          entry ? Guide.review(entry) : Voice.say(nothing)
        when "g"
          other = Guide.other(chosen)
          other ? Guide.start(other) : Guide.toggle(Guide.on ? nil : chosen)
        when "f" then Walker.toggle(chosen)
        when "o" then Settings.wall_tones
        end
      end

      def move(by)
        all = build
        list = of_kind(all)
        if list.empty?
          story = @kind == 0 ? all.select { |one| one.kind == :story }.size : 0
          Voice.say(story > 0 ? tf("{0}: nothing here. Story triggers: {1}. <press End> to hear them.", t(KINDS[@kind][0]), story) : tf("{0}: nothing here.", t(KINDS[@kind][0])))
          return
        end
        ids = list.collect { |one| one.id }
        i = ids.index(@chosen)
        i = i == nil ? (by > 0 ? 0 : list.size - 1) : (i + by) % list.size
        choose(list[i])
        Voice.say("#{describe(list[i])} #{of(i + 1, list.size)}")
      end

      def move_kind(by)
        all = build
        KINDS.size.times do
          @kind = (@kind + by) % KINDS.size
          list = of_kind(all)
          next if list.empty?
          choose(list[0])
          Voice.say("#{t(KINDS[@kind][0])}, #{list.size}. #{describe(list[0])}")
          return
        end
        Voice.say(t("Nothing to list on this map."))
      end

      def where
        World.fresh
        x, y = World.here
        parts = []
        name = Names.map($game_map.map_id)
        parts.push(name + ".") if name
        parts.push(tf("{0} across, {1} down, on a map {2} by {3}.", x + 1, y + 1, $game_map.width, $game_map.height))
        parts.push(World.facing($game_player.direction))
        for d in World::DIRS
          parts.push(World.look(d, beside(d)))
        end
        seen = build.select { |one| one.watch_only? }.collect { |one| t(one.name) }.uniq
        parts.push(Links.now) if Links.now
        parts.push(Dangers.status) if Dangers.status
        parts.push(TimeLine.now) if TimeLine.now
        parts.push(tf("In view but out of reach: {0}.", seen.join(", "))) if !seen.empty?
        parts.join(" ")
      end

      def beside(d)
        to = World.step(World.here, d)
        return t("edge of the map") if !$game_map.valid?(to[0], to[1])
        open = World.open?(World.here, d)
        for event in World.at(to)
          kind, name = Info.classify(event)
          return open ? tf("open, {0}", t(name)) : t(name) if kind and kind != :story
        end
        open ? t("open") : World.blockers(to).empty? ? t("wall") : t("something in the way")
      end

      # ---- In scenes: who can be seen, from left to right ----

      # The whole picture is black: a black tone, as the games fade out with.
      def dark?
        tone = $game_screen.tone
        tone.red < -178 and tone.green < -178 and tone.blue < -178
      end

      # From the player if the scene shows them, else from the middle of the screen (20 squares wide and 15 high).
      def place(event)
        me = $game_player
        shown = (me.character_name != "" and !me.transparent and me.opacity > 38 and me.screen_x.between?(0, 640) and me.screen_y.between?(0, 480))
        at = [event.x, event.y]
        return tf("{0} from you.", World.offset(World.here, at)) if shown and at != World.here
        off = [((event.screen_x - 320) / 32.0).round, ((event.screen_y - 256) / 32.0).round]
        off == [0, 0] ? t("In the middle of the screen.") : tf("{0} from the middle of the screen.", World.offset([0, 0], off))
      end

      def look_around(by)
        return Voice.say(t("The screen is dark.")) if dark?
        here = []
        for event in World.events
          next if !World.alive?(event) || (event.name.to_s =~ /\\cat_actor/ && event.opacity == 0)
          name = person(event)
          here.push([event, name]) if name and in_view?(event)
        end
        return Voice.say(t("Nobody else in view.")) if here.empty?
        here = here.sort_by { |event, name| [event.x, event.y, event.id] }
        i = here.collect { |event, name| event.id }.index(@seen)
        i = i == nil ? (by > 0 ? 0 : here.size - 1) : (i + by) % here.size
        event, name = here[i]
        @seen = event.id
        Voice.say("#{t(name)}. #{place(event)} #{Names.looks(event)} #{of(i + 1, here.size)}")
      end

      def person(event)
        return nil if World.graphic(event) == ""
        known = Names.event($game_map.map_id, event.id)
        return known[1] if known and known[0] == :person and known[1] != ""
        return nil if known and known[0] == :hidden
        who = Names.who(event) # "-": the drawing on a person's sheet is no person
        who ? (who == "-" ? nil : who) : Names.person(World.graphic(event))
      end
    end
  end
end

MoonAccess.on_install("riders") do
  if $moon_game == "main"
    class ::Game_Map
      alias moon_map_update update
      def update
        MoonAccess.guard("riders") { MoonAccess::Riders.keep_riding } if @map_id == 29
        moon_map_update
      end
    end
  end
end
