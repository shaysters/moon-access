# The map as the player can walk it, what its events are, and the ways between two squares.
#
# Whether a step is possible is the game's own rule: Game_Character#passable? as "Mouse 3" redefines it, on
# top of Game_Map#passable?. Squares without an event are worked out once from the same tables the game
# reads, because asking the game about every square of a big map takes too long; the test plan "walls"
# compares the two on every map. Directions are RPG Maker's: 2 down, 4 left, 6 right, 8 up.
module MoonAccess
  module World
    DIRS = [8, 6, 2, 4]
    DX = {8 => 0, 6 => 1, 2 => 0, 4 => -1}
    DY = {8 => -1, 6 => 0, 2 => 1, 4 => 0}
    NOTHING = [0, 108, 408, 118, 509] # commands that do nothing: the end, comments, labels
    extend Words

    class << self
      # ---- Words for directions ----
      # Whole texts for each direction, never glued together: other languages bend them differently in each place.

      def words
        Settings.value("directions")
      end

      def hour(d)
        {8 => 12, 6 => 3, 2 => 6, 4 => 9}[d]
      end

      # The arrow key that walks that way.
      def key_name(d)
        t({8 => k("up|arrow key"), 2 => k("down|arrow key"), 4 => k("left|arrow key"), 6 => k("right|arrow key")}[d])
      end

      # "go ..." and "then ...": up, north, to 12 o'clock.
      def toward(d)
        case words
        when 2 then tf("to {0} o'clock", hour(d))
        when 1 then t({8 => k("north"), 2 => k("south"), 4 => k("west"), 6 => k("east")}[d])
        else t({8 => k("up"), 2 => k("down"), 4 => k("left"), 6 => k("right")}[d])
        end
      end

      # The direction by itself, as the name of a side.
      def side_word(d)
        case words
        when 2 then tf("{0} o'clock", hour(d))
        when 1 then t({8 => k("north|name of a side"), 2 => k("south|name of a side"), 4 => k("west|name of a side"), 6 => k("east|name of a side")}[d])
        else t({8 => k("up|name of a side"), 2 => k("down|name of a side"), 4 => k("left|name of a side"), 6 => k("right|name of a side")}[d])
        end
      end

      # The name of a way across the screen, English like every name in the code.
      def path_name(d)
        case words
        when 2 then {8 => k("Path to 12 o'clock"), 2 => k("Path to 6 o'clock"), 4 => k("Path to 9 o'clock"), 6 => k("Path to 3 o'clock")}[d]
        when 1 then {8 => k("Path north"), 2 => k("Path south"), 4 => k("Path west"), 6 => k("Path east")}[d]
        else {8 => k("Path up"), 2 => k("Path down"), 4 => k("Path left"), 6 => k("Path right")}[d]
        end
      end

      def facing(d)
        return "" if hour(d) == nil
        case words
        when 2 then tf("Facing {0} o'clock.", hour(d))
        when 1 then t({8 => k("Facing north."), 2 => k("Facing south."), 4 => k("Facing west."), 6 => k("Facing east.")}[d])
        else t({8 => k("Facing up."), 2 => k("Facing down."), 4 => k("Facing left."), 6 => k("Facing right.")}[d])
        end
      end

      # What is on that side: "Up: wall."
      def look(d, what)
        case words
        when 2 then tf("{0} o'clock: {1}.", hour(d), what)
        when 1 then tf({8 => k("North: {0}."), 2 => k("South: {0}."), 4 => k("West: {0}."), 6 => k("East: {0}.")}[d], what)
        else tf({8 => k("Up: {0}."), 2 => k("Down: {0}."), 4 => k("Left: {0}."), 6 => k("Right: {0}.")}[d], what)
        end
      end

      # A leg of a way: 3 up, 3 north, 3 steps to 12 o'clock.
      def steps(n, d)
        case words
        when 2 then tn(n, "{0} step to {1} o'clock", "{0} steps to {1} o'clock", n, hour(d))
        when 1 then tf({8 => k("{0} north"), 2 => k("{0} south"), 4 => k("{0} west"), 6 => k("{0} east")}[d], n)
        else tf({8 => k("{0} up"), 2 => k("{0} down"), 4 => k("{0} left"), 6 => k("{0} right")}[d], n)
        end
      end

      # Where something is from the player: above you, west of you, at 9 o'clock.
      def side(d)
        case words
        when 2 then tf("at {0} o'clock", hour(d))
        when 1 then t({8 => k("north of you"), 2 => k("south of you"), 4 => k("west of you"), 6 => k("east of you")}[d])
        else t({8 => k("above you"), 2 => k("below you"), 4 => k("left of you"), 6 => k("right of you")}[d])
        end
      end

      # How far and which way from one square to another: "3 up, 2 left", or the hour and the steps across the grid.
      def offset(from, to)
        dx = to[0] - from[0]
        dy = to[1] - from[1]
        return "" if dx == 0 and dy == 0
        if words == 2
          at = (Math.atan2(dx, -dy) * 180 / Math::PI + 360 + 15).to_i % 360 / 30
          at = 12 if at == 0
          n = dx.abs + dy.abs
          return tn(at, "{0} o'clock", "{0} o'clock|where it lies", at) + ", " + tn(n, "{0} step", "{0} steps|how far away", n)
        end
        parts = []
        parts.push(away(dy.abs, dy < 0 ? 8 : 2)) if dy != 0
        parts.push(away(dx.abs, dx < 0 ? 4 : 6)) if dx != 0
        parts.join(", ")
      end

      def away(n, d)
        north = {8 => k("{0} north|how far away"), 2 => k("{0} south|how far away"), 4 => k("{0} west|how far away"), 6 => k("{0} east|how far away")}
        up = {8 => k("{0} up|how far away"), 2 => k("{0} down|how far away"), 4 => k("{0} left|how far away"), 6 => k("{0} right|how far away")}
        tf((words == 1 ? north : up)[d], n)
      end

      def step(at, d)
        [at[0] + DX[d], at[1] + DY[d]]
      end

      def way(from, to)
        dx = to[0] - from[0]
        dy = to[1] - from[1]
        dy < 0 ? 8 : dy > 0 ? 2 : dx < 0 ? 4 : dx > 0 ? 6 : 0
      end

      # ---- The player ----

      def here
        [$game_player.x, $game_player.y]
      end

      # On a map, and the keys walk. Switch 11 is the games' own "immobilize player".
      def control?
        $scene.class.to_s == "Scene_Map" and $game_map.map_id != 0 and !$game_system.map_interpreter.running? and
          !$game_player.move_route_forcing and !$game_temp.message_window_showing and $game_switches[11] != true and
          !$game_temp.player_transferring
      end

      def map?
        $scene.class.to_s == "Scene_Map" and $game_map != nil and $game_map.map_id != 0
      end

      # ---- Steps ----

      # Which events stand where. Built anew for every question, for people move.
      def crowd
        all = {}
        for event in $game_map.events.values
          (all[[event.x, event.y]] ||= []).push(event)
        end
        all
      end

      def fresh
        if @map != $game_map.map_id
          @map = $game_map.map_id
          @open = {}
        end
        @crowd = crowd
      end

      # The way out of (or into) a square in a direction, by its tiles alone: Game_Map#passable? without events.
      def tile_open?(at, d)
        key = (at[1] * 1000 + at[0]) * 10 + d
        known = @open[key]
        return known if known != nil
        bit = (1 << (d / 2 - 1)) & 0x0f
        answer = true
        for layer in [2, 1, 0]
          tile = $game_map.data[at[0], at[1], layer]
          if tile == nil or $game_map.passages[tile] & bit != 0 or $game_map.passages[tile] & 0x0f == 0x0f
            answer = false
            break
          elsif $game_map.priorities[tile] == 0
            break
          end
        end
        @open[key] = answer
      end

      # Would the game let the player step that way now? (fresh must have been called this frame)
      def open?(at, d)
        to = step(at, d)
        return false if to[0] < 0 or to[1] < 0 or to[0] >= $game_map.width or to[1] >= $game_map.height
        return true if $game_player.through
        if @crowd[at] or @crowd[to]
          return $game_player.passable?(at[0], at[1], d) ? true : false
        end
        tile_open?(at, d) and tile_open?(to, 10 - d)
      end

      # For planning a way: like open?, but who will be gone or shot by then does not close it.
      def way_open?(at, d)
        return true if open?(at, d)
        to = step(at, d)
        Dangers.shot_away?(at, to) and tile_open?(at, d) and tile_open?(to, 10 - d)
      end

      # In the order of their numbers; an old Ruby gives a table's values in any order.
      def events
        $game_map.events.values.sort_by { |event| event.id }
      end

      def at(tile)
        @crowd[tile] || []
      end

      # What stands in the way there and stops the player.
      def blockers(tile)
        at(tile).select { |event| !event.through and event.character_name != "" }
      end

      # ---- Pages ----

      def page(event)
        MoonAccess.iv(event, :@page)
      end

      def page_number(event)
        pages = MoonAccess.iv(event, :@event).pages
        now = page(event)
        pages.each_index { |i| return i if pages[i].equal?(now) }
        -1
      end

      def commands(event)
        now = page(event)
        now ? now.list : []
      end

      # The graphic a sighted player sees; developers use fully transparent people as markers.
      def graphic(event)
        event.opacity <= 0 || event.transparent ? "" : event.character_name.to_s.strip
      end

      def switch_name(id)
        $data_system.switches[id].to_s.strip
      end

      def variable_name(id)
        $data_system.variables[id].to_s.strip
      end

      def touch?(event)
        event.trigger == 1 or event.trigger == 2
      end

      def alive?(event)
        page(event) != nil and MoonAccess.iv(event, :@erased) != true
      end

      # What the page's commands amount to: [does anything, leaves the map, tells something, changes the dark].
      def read(event)
        any = leaves = tells = fog = false
        for c in commands(event)
          next if NOTHING.include?(c.code)
          any = true
          case c.code
          when 201 then leaves = true if c.parameters[0] != 0 or c.parameters[1] != $game_map.map_id
          when 101, 102, 126 then tells = true
          when 204 then fog = true if c.parameters[0] == 1
          end
        end
        [any, leaves, tells, fog]
      end

      # Squares that start something when the player steps on them: Game_Player#check_event_trigger_here.
      def touch_tiles
        tiles = {}
        for event in $game_map.events.values
          next if !alive?(event) or !touch?(event) or !event.over_trigger? or Dangers.moves?(event)
          any, leaves = read(event)
          key = [event.x, event.y]
          tiles[key] = [event, leaves] if any and (leaves or tiles[key] == nil)
        end
        tiles
      end

      # Some ways out have no door: an event that always runs watches the variables "player x" and "player y".
      # Only a comparison whose own branch takes the player away counts: map 39 also compares y with 29, but only
      # to start a small scene, and map 38 asks for x inside "y at most 1" to tell its two roads apart.
      # ends: also those that only turn the player back (map 40): nobody walks on past them either.
      def exit_lines(ends = false)
        lines = []
        for event in $game_map.events.values
          next if !alive?(event) or ![3, 4].include?(event.trigger) or !(ends or read(event)[1])
          inside = nil
          list = commands(event)
          for i in 0...list.size
            c = list[i]
            inside = nil if inside and c.indent <= inside
            next if inside or c.code != 111 or c.parameters[0] != 1 or c.parameters[2] != 0
            name = variable_name(c.parameters[1])
            next if name != "player x" and name != "player y"
            branch = (list[i + 1, list.size] || [])
            stop = 0
            stop += 1 while stop < branch.size and branch[stop].indent > c.indent
            next if !branch[0, stop].any? { |one| one.code == 201 or (one.code == 209 and one.parameters[0] == -1 and one.parameters[1].list.any? { |m| m.code.between?(1, 14) }) }
            inside = c.indent
            lines.push([name == "player x" ? 0 : 1, c.parameters[4], c.parameters[3]])
          end
        end
        lines
      end

      def compare(a, op, b)
        case op
        when 0 then a == b
        when 1 then a >= b
        when 2 then a <= b
        when 3 then a > b
        when 4 then a < b
        when 5 then a != b
        end
      end

      def past?(line, tile)
        compare(tile[line[0]], line[1], line[2])
      end

      # The end of a branch that is not run: the next line at the same depth (Interpreter#command_skip).
      def skip(list, i)
        depth = list[i].indent
        i += 1
        i += 1 while i < list.size and list[i].indent > depth
        i
      end
    end
  end

  # ---- Squares where the game itself moves the player on ----
  # Slanted stairs, gaps, doorways that walk you through: touch events with a move route for the player.
  # The commands are followed as Interpreter and Game_Character would run them. What cannot be told for
  # certain gives nil, and the route then goes around it as it does around a scene.
  module Pushes
    # Switches and variables such an event sets only to do its own work.
    OWN = ["IMMOBILIZE PLAYER", "player x", "player y", "scn x player [exclusive]", "scn y player [exclusive]",
           "~player jumped up", "Middleage 3 - cliff < side"]
    # Those that tell which way such a square jumps: onto the table and off it again (map 56), over a gap and back
    # (map 47). Once used, it does something else, and its page is read as it is now: so a way uses it only once.
    SIDES = ["~player jumped up", "Middleage 3 - cliff < side"]

    class << self
      def flips?(event)
        World.commands(event).any? do |c|
          (c.code == 121 and (c.parameters[0]..c.parameters[1]).to_a.any? { |id| SIDES.include?(World.switch_name(id)) }) or
            (c.code == 122 and (c.parameters[0]..c.parameters[1]).to_a.any? { |id| SIDES.include?(World.variable_name(id)) })
        end
      end

      def moves?(event)
        World.touch?(event) and World.commands(event).any? do |c|
          c.code == 209 and c.parameters[0] == -1 and c.parameters[1].list.any? { |m| m.code.between?(1, 14) }
        end
      end

      def all
        found = {}
        for event in $game_map.events.values
          found[[event.x, event.y]] = event if World.alive?(event) and moves?(event)
        end
        found
      end

      # It only moves the player and tells no story. A scene takes over when the player is left held.
      def quiet?(event)
        held = false
        for c in World.commands(event)
          case c.code
          when 0, 108, 408, 111, 411, 412, 250, 106, 210, 509, 118 then nil
          when 209
            return false if c.parameters[0] != -1
          when 121
            return false if !(c.parameters[0]..c.parameters[1]).to_a.all? { |id| OWN.include?(World.switch_name(id)) }
            held = (c.parameters[2] == 0) if c.parameters[0] <= 11 and c.parameters[1] >= 11
          when 122
            return false if !(c.parameters[0]..c.parameters[1]).to_a.all? { |id| OWN.include?(World.variable_name(id)) }
          else return false
          end
        end
        !held
      end

      def jump?(event)
        World.commands(event).any? { |c| c.code == 209 and c.parameters[0] == -1 and c.parameters[1].list.any? { |m| m.code == 14 } }
      end

      # Where the player comes to rest when the event starts with them on a square, facing that way:
      # [square, facing, jumped, starts what lies there], or nil.
      def after(event, at, facing)
        walk = Walk.new(event, at, facing)
        walk.run ? [walk.at, walk.facing, walk.jumped, walk.fires] : nil
      end
    end

    class Walk
      attr_reader :at, :facing, :jumped, :fires

      def initialize(event, at, facing)
        @event = event
        @at = at
        @facing = facing
        @jumped = @fires = false
        @through = $game_player.through
        @fixed = MoonAccess.iv($game_player, :@direction_fix)
        @variables = {}
        @switches = {}
        @passed = []
      end

      def run
        list = World.commands(@event)
        i = 0
        loose = false # a route was set and the event went on without waiting for its end
        while i < list.size
          c = list[i]
          case c.code
          when 111
            yes = holds(c.parameters)
            return false if yes == nil
            if !yes
              i = World.skip(list, i)
              i += 1 if i < list.size and list[i].code == 411
              next
            end
          when 411
            i = World.skip(list, i)
            next
          when 121
            (c.parameters[0]..c.parameters[1]).each { |id| @switches[id] = (c.parameters[2] == 0) }
          when 122 then variable(c.parameters)
          when 209
            if c.parameters[0] == -1
              return false if loose or c.parameters[1].repeat or !route(c.parameters[1])
              loose = true
            end
          when 210 then loose = false
          when 106 then return false if loose and @passed.size > 1 # it may be over before the steps are
          when 112, 113, 117, 201, 202, 115 then return false
          end
          i += 1
        end
        # When the event is over before the steps are, every square on the way can start something
        # (Game_Player#update asks after each step); only the last one is understood here.
        if loose
          touch = World.touch_tiles
          return false if (@passed[0..-2] || []).any? { |tile| touch[tile] }
          @fires = !@passed.empty?
        end
        true
      end

      def variable(p)
        value = nil
        if p[2] == 0
          case p[3]
          when 0 then value = p[4]
          when 1 then value = @variables.has_key?(p[4]) ? @variables[p[4]] : $game_variables[p[4]]
          when 6
            thing = p[4] == -1 ? nil : p[4] == 0 ? @event : $game_map.events[p[4]]
            place = p[4] == -1 ? @at : thing ? [thing.x, thing.y] : nil
            value = place[p[5]] if place and (p[5] == 0 or p[5] == 1)
            value = @facing if p[4] == -1 and p[5] == 2
          end
        end
        (p[0]..p[1]).each { |id| @variables[id] = value }
      end

      def number(id)
        @variables.has_key?(id) ? @variables[id] : $game_variables[id]
      end

      def holds(p)
        case p[0]
        when 0
          now = @switches.has_key?(p[1]) ? @switches[p[1]] : $game_switches[p[1]]
          (now ? true : false) == (p[2] == 0)
        when 1
          a = number(p[1])
          b = p[2] == 0 ? p[3] : number(p[3])
          a == nil || b == nil ? nil : World.compare(a, p[4], b)
        when 2
          ($game_self_switches[[$game_map.map_id, @event.id, p[1]]] == true) == (p[2] == 0)
        when 6 then p[1] == -1 ? @facing == p[2] : nil
        end
      end

      def turn(d)
        @facing = d if !@fixed
      end

      def open?(at, d)
        to = World.step(at, d)
        $game_map.valid?(to[0], to[1]) and (@through or World.open?(at, d))
      end

      def move(to)
        @at = to
        @passed.push(to)
      end

      # False: the game would stay there until the way is free, or we cannot tell.
      def route(route)
        @passed = []
        for m in route.list
          case m.code
          when 1, 2, 3, 4
            return false if !go({1 => 2, 2 => 4, 3 => 6, 4 => 8}[m.code], route)
          when 5 then return false if !slant(2, 4, route)
          when 6 then return false if !slant(2, 6, route)
          when 7 then return false if !slant(8, 4, route)
          when 8 then return false if !slant(8, 6, route)
          when 12 then return false if !go(@facing, route)
          when 13
            fixed = @fixed
            @fixed = true
            went = go(10 - @facing, route)
            @fixed = fixed
            return false if !went
          when 14
            x, y = m.parameters
            if x != 0 or y != 0
              turn(x.abs > y.abs ? (x < 0 ? 4 : 6) : (y < 0 ? 8 : 2))
              to = [@at[0] + x, @at[1] + y]
              # Game_Character#jump only asks whether the square it lands on can be stood on.
              return false if !(@through or $game_player.passable?(to[0], to[1], 0))
              @jumped = true
              move(to)
            end
          when 16 then turn(2)
          when 17 then turn(4)
          when 18 then turn(6)
          when 19 then turn(8)
          when 22 then turn(10 - @facing)
          when 9, 10, 11, 20, 21, 23, 24, 25, 26, 45 then return false
          when 27 then @switches[m.parameters[0]] = true
          when 28 then @switches[m.parameters[0]] = false
          when 35 then @fixed = true
          when 36 then @fixed = false
          when 37 then @through = true
          when 38 then @through = false
          end
        end
        true
      end

      def go(d, route)
        turn(d)
        if open?(@at, d)
          move(World.step(@at, d))
          true
        else
          route.skippable
        end
      end

      # Game_Character#move_lower_left and its three sisters.
      def slant(a, b, route)
        if !@fixed
          @facing = b if @facing == 10 - b
          @facing = a if @facing == 10 - a
        end
        if (open?(@at, a) and open?(World.step(@at, a), b)) or (open?(@at, b) and open?(World.step(@at, b), a))
          move(World.step(World.step(@at, a), b))
          true
        else
          route.skippable
        end
      end
    end
  end

  # One key press on a way, and where it really puts the player.
  class Step
    attr_accessor :dir, :from, :on, :to, :facing, :jumps, :crosses, :flips

    def initialize(dir, from, on)
      @dir = dir
      @from = from
      @on = @to = on
      @facing = dir
      @jumps = false
      @crosses = []
      @flips = [] # the events on it that work only once
    end

    def carries?
      @on != @to
    end

    def slants?
      carries? and !@jumps and @to[0] != @on[0] and @to[1] != @on[1]
    end
  end

  # Ways from one square to every other: as few scenes on the way as possible, then as few steps, then as
  # few turns. Leaving the map on the way counts for more than any scene.
  class Routes
    attr_reader :start, :touch, :cost

    def initialize(start, facing = 0)
      World.fresh
      @start = start
      @facing = facing
      @touch = World.touch_tiles
      @pushes = Pushes.all
      for tile, event in @pushes.to_a
        @touch.delete(tile) if @touch[tile] and @touch[tile][0].equal?(event) and Pushes.quiet?(event)
      end
      # Past such a line the player is on the next map, or was turned back: no way leads on from there. Map 38 has
      # two roads that only met along the top row, and the guide led to the turning back again and again.
      @exits = World.exit_lines(true)
      @exits.reject! { |line| World.past?(line, start) }
      @cost = {start => 0} # crossings * 100000 + steps
      @back = {start => []}
      @used = {start => []} # what works only once and was used on the way to a square
      search
    end

    def search
      # Squares wait by cost: hardly ever more than two or three kinds of crossing cost on one map.
      waiting = {0 => {0 => [@start]}}
      done = {}
      while !waiting.empty?
        level = waiting.keys.min
        steps = waiting[level]
        while !steps.empty?
          n = steps.keys.min
          for tile in steps.delete(n)
            next if done[tile] or @cost[tile] != level * 100000 + n
            done[tile] = true
            next if @exits.any? { |line| World.past?(line, tile) }
            for d in World::DIRS
              taken = take(tile, d)
              next if taken == nil
              to = taken.is_a?(Step) ? taken.to : taken
              next if done[to]
              used = @used[tile]
              if taken.is_a?(Step) and !taken.flips.empty?
                next if taken.flips.any? { |id| used.include?(id) }
                used = (used + taken.flips).uniq.sort
              end
              more = 0
              if taken.is_a?(Step)
                taken.crosses.each { |event| more += (@touch[[event.x, event.y]] || [])[1] ? 100 : 1 }
              end
              more += 1 if Dangers::Throwers.quick?(to)
              more += 3 if Dangers.spikes?(to)
              more += 100 if more == 0 and @exits.any? { |line| World.past?(line, to) }
              cost = (level + more) * 100000 + n + 1
              old = @cost[to]
              next if old != nil and old < cost
              # Of two ways equally long the one that has used less; only those that used the same are kept together.
              if old != cost or (used.size < @used[to].size and (used - @used[to]).empty?)
                @back[to] = []
                @used[to] = used
              end
              @back[to].push([tile, d, taken]) if @used[to] == used
              next if old == cost
              @cost[to] = cost
              ((waiting[level + more] ||= {})[n + 1] ||= []).push(to)
            end
          end
        end
        waiting.delete(level)
      end
    end

    # What pressing that key there does: a square, a Step when more happens, nil when the player stays.
    def take(tile, d)
      to = World.step(tile, d)
      if !World.way_open?(tile, d)
        # Walking against it starts it (Game_Character#move_..., check_event_trigger_touch).
        push = @pushes[to]
        return nil if push == nil or push.over_trigger?
        step = Step.new(d, tile, tile)
        return nil if !carry(step, push, tile) or step.to == tile
        return step
      end
      push = @pushes[to]
      if push and push.over_trigger?
        step = Step.new(d, tile, to)
        carry(step, push, to)
        return step
      end
      return to if @touch[to] == nil
      step = Step.new(d, tile, to)
      step.crosses.push(@touch[to][0])
      step
    end

    # False when nobody can tell where this ends.
    def carry(step, push, at)
      4.times do
        step.crosses.push(push) if !Pushes.quiet?(push)
        step.flips.push(push.id) if Pushes.flips?(push)
        land = Pushes.after(push, at, step.facing)
        if land == nil
          step.crosses.push(push) if !step.crosses.include?(push)
          return false
        end
        step.to = land[0]
        step.facing = land[1]
        step.jumps = true if land[2]
        return true if !land[3] or land[0] == at
        at = land[0]
        push = @pushes[at]
        if push == nil or !push.over_trigger?
          step.crosses.push(@touch[at][0]) if @touch[at]
          return true
        end
      end
      false
    end

    def reaches?(tile)
      @cost[tile] != nil
    end

    def steps(tile)
      @cost[tile] ? @cost[tile] % 100000 : -1
    end

    # The steps to a square with the fewest turns among the shortest ways, or nil.
    def path(goal)
      return nil if @cost[goal] == nil
      # Every square on any of the shortest ways, then the turns forward from the start.
      on = {goal => true}
      line = [goal]
      for tile in line
        for from, d, taken in @back[tile]
          next if on[from]
          on[from] = true
          line.push(from)
        end
      end
      best = {@start => {@facing => [0, nil]}}
      for tile in line.sort_by { |one| @cost[one] }
        next if tile == @start
        best[tile] = {}
        for from, d, taken in @back[tile]
          for before, known in best[from]
            turns = known[0] + (before != 0 && before != d ? 1 : 0)
            old = best[tile][d]
            best[tile][d] = [turns, [from, before, taken]] if old == nil or turns < old[0]
          end
        end
      end
      tile = goal
      d = best[goal].to_a.sort_by { |one| [one[1][0], World::DIRS.index(one[0]) || 0] }[0][0]
      path = []
      while tile != @start
        from, before, taken = best[tile][d][1]
        path.unshift(taken.is_a?(Step) ? taken : Step.new(d, from, tile))
        tile = from
        d = before
      end
      path
    end

    def tiles
      @cost.keys
    end

    extend Words

    # The note of a stretch, which can hold both, in the player's language.
    def self.note(note)
      note.sub(" with a jump", t(" with a jump")).sub(" over a slope", t(" over a slope"))
    end

    # Straight stretches: [direction, steps, what the ground does].
    def self.legs(path)
      legs = []
      for step in path
        note = step.jumps ? k(" with a jump") : step.slants? ? k(" over a slope") : ""
        if legs.empty? or legs[-1][0] != step.dir
          legs.push([step.dir, 1, note])
        else
          legs[-1][1] += 1
          legs[-1][2] += note if !legs[-1][2].include?(note)
        end
      end
      legs
    end

    # What the way sets off before its last square.
    def self.crosses(path)
      all = []
      (path[0..-2] || []).each { |step| all += step.crosses }
      all
    end
  end
end
