# The scenes with enemies: Neil's arcade game (Minisode 1) and the long school hallway (first game, maps
# 62, 63 and 129). What hurts is read from the events: touching it calls "Get Hit" (Minisode 1, common
# event 7), sets one of the first game's "hit" switches, or throws the player back.
#
# These games count in frames, and an enemy walks its round by fixed rules (no chance in any of their
# routes). So a copy of each one is walked ahead by the game's own code, Game_Character#update: where the
# enemy will be in the next seconds is then known, not guessed. A second copy walks along with the real one;
# the moment the two differ, both are made anew.
module MoonAccess
  module Dangers
    AHEAD = 800                  # frames, 20 seconds
    extend Words
    HURT = [k("Hit by a flying globe, pushed back."), k("Hit by a flying computer, pushed back."), k("Hit by spikes, thrown back.")]
    HITS = {270 => k("Hit by a zombie, pushed back."), 493 => k("Hit by a rolling ball, pushed back."), 273 => k("Hit by a horse.")}
    DOWN_FOR = 164               # frames a shot zombie lies there: the waits of 2, 50 and 30 in common event 92, two frames each
    PLAIN = [0, 1, 2, 3, 4, 14, 15, 29, 30, 31, 32, 33, 34, 35, 36, 39, 40, 41]
    THROWN = {13 => k("Flying globe"), 19 => k("Flying computer"), 24 => k("Flying computer"), 26 => k("Flying computer")} # map 63
    @all = {}
    @clock = @explained_times = 0
    @map = nil
    @down = {}  # shot zombies: event id => [event, when it fell]
    @keep = ""

    # Laid over a copy, which must not start anything.
    module Quiet
      def check_event_trigger_touch(x, y)
      end

      def start
      end
    end

    class Danger
      attr_reader :event, :name, :still, :line, :moved_at
      attr_accessor :pulse_at, :said_at, :aimed_at

      def initialize(event, name, still, line)
        @event = event
        @name = name
        @still = still
        @line = line          # squares a thrown thing flies over, {} for the others
        @pulse_at = 0
        @said_at = @aimed_at = -100000
        @moved_at = -1000
        @tile = [event.x, event.y]
        @holds = 0            # its coming flights that the mod keeps away
        @seen = []            # thrown things and others without a round of their own: [square, since]
        @page = MoonAccess.iv(event, :@page)
        ghosts
      end

      def same?(event)
        @event.equal?(event) and MoonAccess.iv(event, :@page).equal?(@page)
      end

      def at
        [@event.x, @event.y]
      end

      def routed?
        @lead != nil
      end

      # Walks a fixed round that can be worked out.
      def round?
        route = MoonAccess.iv(@event, :@move_route)
        !@still and MoonAccess.iv(@event, :@move_type) == 3 and @event.through and !@event.move_route_forcing and
          route != nil and route.repeat and route.list.size > 1 and route.list.all? { |m| PLAIN.include?(m.code) }
      end

      def ghosts
        @lead = nil
        return if !round?
        @lead = copy
        @beside = copy
        moves = MoonAccess.iv(@event, :@move_route).list.collect { |m| m.code }
        @moves = moves.any? { |code| code.between?(1, 14) }
        # Every round ends further on than it began: straight steps only, more one way than the other.
        away = [moves.select { |code| code == 3 }.size - moves.select { |code| code == 2 }.size,
                moves.select { |code| code == 1 }.size - moves.select { |code| code == 4 }.size]
        @one_way = (away != [0, 0] and !moves.any? { |code| code.between?(5, 14) })
        @now = @far = 0
        @runs = [[at, 0]]     # squares and when it comes to each; it leaves when the next one begins
        @lane = {at => 1}
        @frozen = 0
      end

      def copy
        twin = @event.dup
        twin.extend(Quiet)
        twin
      end

      # Some only stand there and hurt, like those that spit the olives in Neil's garden level: a way must go around.
      def walks?
        !@still and (@seen.size > 1 or !@line.empty? or (@lead != nil and @moves))
      end

      # Everything about it that changes from frame to frame.
      def state(c)
        [c.x, c.y, c.real_x, c.real_y, MoonAccess.iv(c, :@wait_count), MoonAccess.iv(c, :@jump_count),
         MoonAccess.iv(c, :@stop_count), MoonAccess.iv(c, :@move_route_index)]
      end

      def tick(clock)
        if at != @tile
          @tile = at
          @moved_at = clock
          @seen.push([at, clock])
          @seen.shift if @seen.size > 120
          launched(clock) if @kept and at == @kept[1][0][0]
        end
        if @lead == nil
          ghosts if !@still and round?
          return
        end
        real = state(@event)
        if real == state(@beside)
          @frozen += 1        # too far from the player: the game does not move it
        else
          WALK.bind(@beside).call
          if real != state(@beside)
            Dangers.lost += 1
            return ghosts
          end
          @now += 1
          @frozen = 0
        end
        n = 0
        while @far < @now + AHEAD and n < 60
          WALK.bind(@lead).call
          @far += 1
          n += 1
          if @lead.x != @runs[-1][0][0] or @lead.y != @runs[-1][0][1]
            tile = [@lead.x, @lead.y]
            @runs.push([tile, @far])
            @lane[tile] = (@lane[tile] || 0) + 1
          end
        end
        while @runs.size > 1 and @runs[1][1] <= @now
          tile = @runs.shift[0]
          # A ball that only ever rolls on to the left (main game, map 129) does not come back.
          if @one_way and (@lane[tile] -= 1) <= 0
            @lane.delete(tile)
          end
        end
      end

      def frozen?
        @lead != nil and @frozen > 3
      end

      def settled?
        @still or @lead == nil or @far >= @now + 300
      end

      # Its round leads over this square. A lane is kept whole: what it has walked it walks again, unless it only goes one way.
      def lane?(tile)
        return false if @still or Throwers.thing?(@event)
        return true if @line[tile]
        @lead ? @lane[tile] != nil : (@name != "Zombie" and learnt.any? { |one| one[0] == tile })
      end

      # The rhythm of something thrown again and again: its last flights, [square, from, to], and how long between two.
      def learnt
        return [] if @seen.size < 2 or Dangers.clock - @seen[-1][1] > 260
        list = []
        @seen.each_index { |i| list.push([@seen[i][0], @seen[i][1], i + 1 < @seen.size ? @seen[i + 1][1] : Dangers.clock]) }
        list.select { |one| @line.empty? or @line[one[0]] }
      end

      # How it flies: [frames between two, [[square, from, to], ...] counted from the start, when the last was due, whether
      # that one was held back].
      def rhythm
        return @kept if @kept
        every, before, last = period
        return nil if every == nil
        flight = learnt.select { |one| one[1] >= before and one[1] < last }
        [every, flight.collect { |tile, from, to| [tile, from - before, to - before] }, last, false]
      end

      # The next flights stay away. False when its rhythm is not known.
      def hold(flights)
        return false if @line.empty? or rhythm == nil
        @holds = flights if flights > @holds
        true
      end

      # It is about to be sent off from this square: is that one held back? The rhythm goes on.
      def held_back?(tile)
        return false if @holds <= 0 or !@line[tile] or (known = rhythm) == nil
        @holds -= 1
        @kept = [known[0], known[1], Dangers.clock, true]
        @flights = 0
        true
      end

      # Flying again: after three flights the rhythm can be read from them once more.
      def launched(clock)
        @kept = [@kept[0], @kept[1], clock, false]
        @flights += 1
        @kept = nil if @flights >= 4
      end

      def period
        starts = []
        @seen.each_index { |i| starts.push(@seen[i][1]) if @line[@seen[i][0]] and (i == 0 or !@line[@seen[i - 1][0]]) }
        return nil if starts.size < 3
        a = starts[-1] - starts[-2]
        b = starts[-2] - starts[-3]
        (a - b).abs <= 2 && a > 8 && Dangers.clock - starts[-1] < a + 12 ? [a, starts[-2], starts[-1]] : nil
      end

      def enter(plan)
        return if @still or Throwers.thing?(@event)
        if Dangers.shootable?(self)
          # Not waited for, but nobody runs from a rolling ball into one. Where it goes next is chance; around where it
          # is now it will be for a while.
          plan.add(at, 0, 200)
          World::DIRS.each { |d| plan.add(World.step(at, d), 0, 200) }
          return
        end
        if @lead
          if frozen?
            @lane.keys.each { |tile| plan.always(tile) }
            return
          end
          @runs.each_index do |i|
            tile, from = @runs[i]
            to = i + 1 < @runs.size ? @runs[i + 1][1] : @far
            plan.add(tile, from - @now, to - @now)
          end
        elsif !@line.empty?
          every, flight, last, held = rhythm
          return @line.keys.each { |tile| plan.always(tile) } if every == nil
          n = held ? 1 : 0
          while last + n * every - Dangers.clock < AHEAD
            start = last + n * every - Dangers.clock
            flight.each { |tile, from, to| plan.add(tile, start + from - 2, start + to + 2) } if n == 0 or n > @holds
            n += 1
          end
        elsif @name != "Zombie"
          learnt.each { |tile, from, to| plan.always(tile) }
        end
      end
    end

    # The two booby traps of the first game's hallway (map 63). Whoever steps on their column sets one off: after 16
    # frames a globe or computer flies down the row the game calls quick, or after 32 down the other one, which is
    # chance (variable 47). A hit throws the player back in front of the column, so the next one comes, and so on: the
    # guide once led into it 72 times in a row (2026-12-26). It cannot be waited for, only gone through: onto the
    # column in the slow row, then a step aside if it is that row's turn, and on once the thing is past.
    module Throwers
      # switch that is on from the step until it is over, the thing, column, [quick row, slow row], what throws it
      ALL = [[268, 13, 27, [11, 12], 32], [269, 26, 47, [12, 11], 17]]
      THINGS = [13, 19, 24, 26]

      class << self
        def here?
          $moon_game == "main" and $game_map.map_id == 63
        end

        def thing?(event)
          here? and THINGS.include?(event.id)
        end

        def at(tile)
          here? ? ALL.find { |one| one[2] == tile[0] and one[3].include?(tile[1]) } : nil
        end

        # The row that leaves no time for a step aside: ways lead through the other one.
        def quick?(tile)
          one = at(tile)
          one != nil and one[3][0] == tile[1]
        end

        def sets_off?(tile)
          one = at(tile)
          one != nil and !$game_switches[one[0]]
        end

        def tick
          return if !here?
          here = World.here
          if here != @tile
            @tile = here
            @came = Dangers.clock
          end
          @since ||= {}
          for one in ALL
            on = $game_switches[one[0]] == true
            @since[one[0]] = on ? (@since[one[0]] || Dangers.clock) : nil
          end
        end

        # On such a column: :aside when the thing comes down this row, :wait while it is not past, or nil.
        def state
          here = World.here
          one = at(here)
          return nil if one == nil or @since == nil
          since = @since[one[0]]
          # It goes off when the step ends, a moment after the square has changed.
          return Dangers.clock - (@tile == here ? @came : Dangers.clock) < 24 ? :wait : nil if since == nil
          return :wait if Dangers.clock - since < 3 # the row is not drawn yet
          thing = $game_map.events[one[1]]
          return nil if thing == nil or thing.x < here[0] or (thing.y < one[3].min and Dangers.clock - since > 20)
          one[3][$game_variables[47].to_i == 0 ? 0 : 1] == here[1] ? :aside : :wait
        end

        # The row has just been drawn. The spikes of this hallway jump about, and when they lie on the square to step
        # aside to, nobody gets out of the way. When they leave only the quick row to enter by, a person has half a
        # second to hear it and press the key. Then it flies down the other row.
        def drawn(thrower)
          one = at(World.here)
          return if one == nil or one[4] != thrower or !Settings.on?("holdshots")
          row = $game_variables[47].to_i == 0 ? 0 : 1
          return if one[3][row] != World.here[1] or (aside and (row == 1 or Walker.on))
          $game_variables[47] = 1 - row
          MoonAccess.log("[Dangers] spikes beside #{World.here.inspect}: it flies down the other row") if MoonAccess.tests
        end

        # The square to step aside to, and the direction.
        def aside
          here = World.here
          one = at(here)
          row = one[3].find { |y| y != here[1] }
          d = row < here[1] ? 8 : 2
          to = [here[0], row]
          World.fresh
          World.way_open?(here, d) && !Dangers.spikes?(to) ? [to, d] : nil
        end
      end
    end

    # Which squares enemies are on, and when, in frames from now.
    class Traffic
      def initialize
        @slots = {}
        @always = {}
        @sorted = {}
      end

      def add(tile, from, to)
        (@slots[tile] ||= []).push([from, to]) if to > 0
      end

      def always(tile)
        @always[tile] = true
      end

      def on(tile)
        list = @slots[tile]
        return list if list == nil or @sorted[tile]
        @sorted[tile] = true
        list = list.sort
        joined = [list[0].dup]
        for from, to in list
          if from <= joined[-1][1]
            joined[-1][1] = to if to > joined[-1][1]
          else
            joined.push([from, to])
          end
        end
        @slots[tile] = joined
      end

      def busy?(tile, from, to)
        return true if @always[tile]
        list = on(tile)
        return false if list == nil
        return true if to > AHEAD - 60
        for a, b in list
          return a < to if b > from
        end
        false
      end

      # When the next enemy comes to a square that is free then.
      def free_until(tile, from)
        return from if @always[tile]
        list = on(tile)
        return AHEAD if list == nil
        for a, b in list
          return [a, from].max if b > from
        end
        AHEAD - 60
      end
    end

    class << self
      attr_reader :clock, :all, :aim, :hits, :hearts
      attr_accessor :lost

      def here?
        return false if !World.map?
        map = $game_map.map_id
        $moon_game == "main" ? [62, 63, 129].include?(map) : $moon_game == "m1" && (map == 18 || map.between?(23, 27) || map == 30 || map == 34)
      end

      def action?
        @map != nil
      end

      def arcade?
        @map != nil and $moon_game == "m1"
      end

      # Frames in a second of the player's, as slow as they have set these parts.
      def rate
        40.0 * Settings.speed
      end

      def moves?(event)
        d = @all[event.id]
        d != nil and d.event.equal?(event) and d.walks?
      end

      def lane?(tile)
        !through? && on_round?(tile)
      end

      def on_round?(tile)
        @all.values.any? { |d| d.lane?(tile) }
      end

      # The gap the guide had counted on can close in the last moment, and then no square near may stay free for long:
      # the player stood in the olives' way with nothing to hear that would have helped, and lost all four hearts (the
      # remaster, 2026-12-26). It was the guide that led them there, so then no enemy touches them until they stand on a
      # safe square again.
      def let_through
        return false if !arcade? or !Settings.on?("holdshots")
        @through = @map
        @let_throughs = let_throughs + 1
        through?
      end

      def let_throughs
        @let_throughs || 0
      end

      def through?
        return false if @through == nil
        @through = nil if @through != @map or !arcade? or !on_round?(World.here)
        @through != nil
      end

      # Some shots leave no way through at all: on the way back from the heart in Neil's garden level the olives come
      # every 56 frames and the six steps out take 48, while the way is only free for 32. Then the next ones stay away.
      # What throws is a page that always runs: it puts the shot in place (202) and sends it off (209), over and over.
      # Both are left out for that one flight; its waits go on.
      def hold(tiles, flights)
        any = false
        @all.values.each { |d| any = true if tiles.any? { |tile| d.line[tile] } and d.hold(flights) }
        any
      end

      def putting?(list)
        return false if @map == nil or list[1] != 0
        d = @all[list[0]]
        return false if d == nil or !d.held_back?([list[2], list[3]])
        @held_event = list[0]
        @held_shots = (@held_shots || 0) + 1
        MoonAccess.log("[Dangers] shot #{list[0]} held back at #{@clock}") if MoonAccess.tests
        true
      end

      def sending?(id)
        return false if @held_event == nil or id != @held_event
        @held_event = nil
        true
      end

      def held_shots
        @held_shots || 0
      end

      def settled?
        @map == nil or @all.values.all? { |d| d.settled? }
      end

      # Where they are now.
      def spikes
        @map == nil ? [] : @all.values.select { |d| d.still }.collect { |d| d.at }
      end

      def spikes?(tile)
        @all.values.any? { |d| d.still and d.at == tile }
      end

      def traffic
        plan = Traffic.new
        return plan if through?
        @all.values.each { |d| d.enter(plan) }
        plan
      end

      # Something the player needs to hear to the end: enemies further than three steps away wait for it; near ones do
      # not, and the buzzing goes on.
      # keep: what of it the player cannot do without: when a near enemy cuts it off, it follows the enemy's name.
      # later: cut off by the guide between enemies, it is read once they are gone.
      def let_speak(text, keep = "", later = false)
        till = Voice.clock + Lang.seconds(text)
        @let_speak = till if till > (@let_speak || 0)
        @keep = keep
        @keep_later = later
        @keep_at = World.here
      end

      def speaking?
        Voice.clock < (@let_speak || 0) - 0.5
      end

      # "Go left" is about to cut off what to do with a memento.
      def put_off
        Voice.later(@keep) if @keep_later and @keep != "" and speaking?
        @keep = ""
      end

      # What an enemy's name cuts off right now and the player still needs, on the same square and with no new way begun.
      def unheard
        text = @keep
        @keep = ""
        text != "" && speaking? && !Guide.on && @keep_at == World.here ? text : ""
      end

      def tick
        @clock += 1
        slow
        if !here?
          @map = nil
          @all = {} if !@all.empty?
          @aim = 0
          @hearts = nil
          Voice.quiet
          return
        end
        if @map != $game_map.map_id
          @map = $game_map.map_id
          @held_event = nil
          @all = {}
          @down = {}
          @keep_down = false
          @target = nil
          @look_at = 0
        end
        injuries
        Throwers.tick
        look if @clock >= @look_at
        @all.values.each { |d| d.tick(@clock) }
        @aim = 0
        warn if World.control?
      end

      # The parts with enemies and whac-a-mole can run slower. The games count in frames, so fewer of them do it.
      def slow
        want = (Settings.speed < 1 and (here? or Moles.playing?)) ? Settings.speed : 1.0
        return if want == @speed
        @speed = want
        Graphics.frame_rate = (40 * want * MoonAccess.quick).round
        MoonAccess.log("[Dangers] the game runs at #{(want * 100).round} percent") if MoonAccess.tests
      end

      def look
        @look_at = @clock + (shooting? ? 4 : 8)
        seen = {}
        for event in $game_map.events.values
          next if !World.alive?(event)
          d = @all[event.id]
          if d and d.same?(event)
            seen[event.id] = d
            next
          end
          name, still = name(event)
          next if !name
          seen[event.id] = Danger.new(event, name, still, line(event))
          lay = @down.delete(event.id)
          MoonAccess.log("[Dangers] zombie #{event.id} up again at #{event.x}, #{event.y}, #{(@clock - lay[1]) / 40.0} s") if lay and MoonAccess.tests
        end
        @all.each { |id, d| @down[id] = [d.event, @clock] if seen[id] == nil and shootable?(d) and World.alive?(d.event) }
        @all = seen
      end

      def name(event)
        return nil if !World.touch?(event)
        looks = event.character_name.to_s.strip
        for c in World.commands(event)
          if c.code == 117 and c.parameters[0] == 7 and $moon_game == "m1"
            return [looks =~ /\Asilly monsters/i ? k("Olive") : k("Zombie"), false]
          elsif c.code == 121 and $moon_game == "main"
            return [{270 => k("Zombie"), 493 => k("Rolling ball"), 273 => k("Horse")}[c.parameters[0]], false] if HITS[c.parameters[0]]
          elsif c.code == 209 and c.parameters[0] == -1 and $moon_game == "main"
            route = c.parameters[1].list
            return [k("Spikes"), true] if looks =~ /\A180-switch03/i and route.any? { |m| m.code == 14 and m.parameters[0] < 0 }
            return [THROWN[event.id], false] if @map == 63 and THROWN[event.id] and route.any? { |m| m.code == 13 }
          end
        end
        nil
      end

      # Something thrown: a page that always runs puts it somewhere and sends it off. The squares it flies over.
      def line(event)
        squares = {}
        for other in $game_map.events.values
          next if !World.alive?(other) or other.trigger != 4
          tile = nil
          for c in World.commands(other)
            if c.code == 202 and c.parameters[0] == event.id and c.parameters[1] == 0
              tile = [c.parameters[2], c.parameters[3]]
              tile = nil if !(tile[0] < $game_map.width and tile[1] < $game_map.height) or tile[1] == 0
            elsif c.code == 209 and c.parameters[0] == event.id and tile
              squares[tile] = true
              for m in c.parameters[1].list
                next if !m.code.between?(1, 4)
                tile = World.step(tile, {1 => 2, 2 => 4, 3 => 6, 4 => 8}[m.code])
                squares[tile] = true
              end
              tile = nil
            end
          end
        end
        squares
      end

      def distance(a, b)
        (a[0] - b[0]).abs + (a[1] - b[1]).abs
      end

      def near?(d, me)
        dx = (d.at[0] - me[0]).abs
        dy = (d.at[1] - me[1]).abs
        return dx + dy <= 6 && (dx == 0 || dy == 0) if d.still
        # Thrown things and horses wait somewhere else until their moment.
        dx <= 9 and dy <= 9 and (@clock - d.moved_at < 120 or dx + dy <= 3)
      end

      def warn
        me = World.here
        near = @all.values.select { |d| near?(d, me) }.sort_by { |d| [distance(d.at, me), d.event.id] }
        shoot(near, me)
        for d in near[0, 4]
          next if !Settings.on?("dangers") or @clock < d.pulse_at
          far = distance(d.at, me)
          d.pulse_at = @clock + ([[0.12 + far * 0.07, 0.15].max, 0.8].min * rate).to_i
          pulse(d.at[0] - me[0], d.at[1] - me[1], far, d.still)
        end
        if !near.empty?
          @near_at = @clock
        elsif @clock - (@near_at || 0) > 1.5 * rate and !Crossing.timing?
          Voice.quiet
        end
        return if @clock < (@speak_at || 0) or Crossing.timing?
        fresh = near.find do |d|
          @clock - d.said_at > (d.still ? 1000 : 12) * rate and (Voice.clock >= (@let_speak || 0) or distance(d.at, me) <= 3)
        end
        return if fresh == nil
        fresh.said_at = @clock
        @speak_at = @clock + (1.2 * rate).to_i
        text = "#{t(fresh.name)}, #{fresh.at == me ? t('right on you') : World.offset(me, fresh.at)}."
        if !@explained
          @explained = true
          text += t(" A buzzing sound marks each danger: left or right ear, high is above you, low is below, faster is closer.")
          @speak_at = @clock + (8 * rate).to_i
          Voice.warn(text)
          Voice.explains(text) { @explained = false } if (@explained_times += 1) < 4
          return
        end
        Voice.warn(text, unheard)
      end

      def pulse(dx, dy, far, still = false)
        pan = [[(dx / 2.0).round, -2].max, 2].min + 3
        height = [[(-dy / 3.0).round, -2].max, 2].min + 3
        volume = [70 - (far - 1) * 5, 15].max
        Sound.play("danger#{pan}#{height}", volume, still ? 150 : 100)
      end

      # The hallway where the player shoots with W, A, S and D (map 129, switch 485 "canshoot(auto)").
      def shooting?
        @map == 129 and $moon_game == "main" and $game_switches[485] == true
      end

      # Where the player can shoot, a zombie is not waited for like an enemy on its round: it comes and gets shot.
      def shootable?(d)
        d.name == "Zombie" and shooting?
      end

      # There a zombie is no wall until it is next to the player: it walks on, or gets shot. Two of them side by side
      # ten squares away left the guide with "No way", and the player standing there until they came.
      def shot_away?(at, to)
        return false if !shooting?
        those = World.blockers(at) + World.blockers(to)
        !those.empty? and distance(to, World.here) > 1 and those.all? { |event| (d = @all[event.id]) and d.name == "Zombie" }
      end

      # How far straight ahead in a direction, or 0.
      def ahead(at, me, d)
        dx = at[0] - me[0]
        dy = at[1] - me[1]
        (dx == 0) != (dy == 0) && World.way(me, at) == d ? dx.abs + dy.abs : 0
      end

      # A zombie stands straight ahead on the way, which goes on so many steps. Walking on towards it leaves no time to
      # shoot. Only for one straight ahead: whoever waited for those beside the way was swarmed.
      def to_shoot?(d, leg)
        me = World.here
        shooting? and @all.values.any? { |one| shootable?(one) and ahead(one.at, me, d).between?(1, [9, leg + 2].min) }
      end

      # A shot zombie on the way gets up before the player is past it.
      def gets_up?(path)
        return false if @down.empty? or !shooting? or (@keep_down and Settings.on?("holdshots"))
        step = Crossing.step_time
        # Its first step after getting up can go to the row beside: so where it lies, and the squares around that.
        for event, fell in @down.values
          i = [path.size, 9].min - 1
          while i >= 0
            if distance([event.x, event.y], path[i].to) <= 1
              return true if @clock + (i + 2) * step + 8 > fell + DOWN_FOR
              break
            end
            i -= 1
          end
        end
        false
      end

      # More get up than the player can shoot: they stood there for long, or were hit. Up to seven come to one place,
      # each gets up after 4 seconds, and nobody shoots faster than about once a second. So from then on the ones shot
      # stay down until the player is past.
      def too_many
        return if @keep_down or !shooting? or !Settings.on?("holdshots")
        @keep_down = true
        MoonAccess.log("[Dangers] too many zombies: those shot stay down") if MoonAccess.tests
        return if @told_keep
        @told_keep = true
        text = t("The zombies get up faster than you can shoot. The mod keeps the ones you shoot down until you are past.")
        Voice.queue(text)
        let_speak(text)
      end

      # The last command of a shot zombie's script would get it up again (command 123, its self switch A off).
      def stays_down?(id, letter)
        return false if !@keep_down or letter != "A" or !shooting? or !Settings.on?("holdshots") or @down[id] == nil
        event = @down[id][0]
        return false if distance([event.x, event.y], World.here) > 12
        @kept_down ||= {}
        MoonAccess.log("[Dangers] zombie #{id} is kept down") if !@kept_down[id] and MoonAccess.tests
        @kept_down[id] = true
      end

      # Zombies wander by chance, and one that steps in from the side touches the player in the same moment: hit 0.4 s after
      # "Shoot down, S.", then pushed back into the next one, nine times in six seconds (2026-12-26). So one can only
      # hurt once it was the one to shoot for two seconds: hearing it, finding the key, and the last shot being over.
      def spared?(event)
        return true if @all[event.id] and @all[event.id].event.equal?(event) and through?
        return false if !shooting? or !Settings.on?("holdshots")
        d = @all[event.id]
        if d == nil or !d.event.equal?(event)
          # One that got up this very moment is not in the list yet, and six of six hits were by those.
          return false if (name(event) || [])[0] != "Zombie"
        else
          return false if !shootable?(d) or (d.equal?(@target) and @clock - (@chance || @clock) >= 2 * rate)
        end
        @spared = (@spared || 0) + 1
        true
      end

      def spared
        @spared || 0
      end

      def kept_down
        (@kept_down || {}).size
      end

      def shoot(near, me)
        return if !shooting?
        # Nearest first, but the one already named stays the target until another is three squares nearer: with one on
        # each side the words changed several times a second, too fast to act on. One on the way counts as three squares
        # nearer too: those behind walk half as fast as the player.
        best = 1000
        pick = nil
        for d in near
          next if d.name != "Zombie" or (d.at[0] == me[0]) == (d.at[1] == me[1]) # on the player's own square no shot reaches it
          score = distance(d.at, me) - (d.equal?(@target) ? 3 : 0) - (Guide.heading != 0 && ahead(d.at, me, Guide.heading) > 0 ? 3 : 0)
          next if score >= best
          best = score
          pick = d
        end
        aim = pick ? World.way(me, pick.at) : 0
        @chance = @clock if !pick.equal?(@target) or aim != @chance_aim
        @chance_aim = aim
        @target = pick
        return if pick == nil
        @aim = aim
        return if @clock - pick.aimed_at <= 2.5 * rate and @aim == @said_aim
        @said_aim = @aim
        pick.aimed_at = pick.said_at = @clock
        @speak_at = @clock + (0.8 * rate).to_i
        Voice.warn(tf("Shoot {0}, {1}.", World.toward(@aim), Keys.at({8 => "w", 4 => "a", 2 => "s", 6 => "d"}[@aim])))
      end

      def injuries
        @hits ||= 0
        if $moon_game == "main"
          @was ||= {}
          for id, words in HITS
            hit = $game_switches[id] == true
            if hit and !@was[id]
              @hits += 1
              Voice.say(t(words))
              too_many if id == 270
              @speak_at = @clock + rate.to_i
            end
            @was[id] = hit
          end
          return
        end
        now = $game_variables[12].to_i
        # A hit takes one heart of four, and the level starts over at none.
        if !Settings.on?("hearts") and now.between?(1, 3)
          $game_variables[12] = 4
          if @hearts and @hearts > now
            @hits += 1
            Voice.say(@kept ? t("Hit.") : t("Hit. No heart lost."))
            @kept = true
            @speak_at = @clock + rate.to_i
          end
          @hearts = 4
          return
        end
        return if now == @hearts
        words = now <= 0 ? none_left : now == 1 ? hearts_left(1) : tn(now, "{0} heart.", "{0} hearts.", now)
        if @hearts
          less = now < @hearts
          @hits += 1 if less
          less ? Voice.say(tf("Hit. {0}", words)) : Voice.queue(words)
          @speak_at = @clock + rate.to_i
        elsif now > 0
          Voice.queue(words)
        end
        @hearts = now
      end

      # A globe, a computer or spikes throw the player back: no switch tells of that, and nothing was said (map 63).
      def thrown_back(id, route)
        return if !Throwers.here? or !route.list.any? { |m| m.code == 13 or (m.code == 14 and m.parameters[0].to_i < 0) }
        words = HURT[id == 13 ? 0 : Throwers::THINGS.include?(id) ? 1 : 2]
        @hits = (@hits || 0) + 1
        Voice.say(t(words))
        @speak_at = (@clock || 0) + rate.to_i
      end

      def none_left
        return t("No hearts left. The level starts over.") if @told
        @told = true
        t("No hearts left. The level starts over. The mod settings, <M>, can slow this down or keep your hearts.")
      end

      def hearts_left(n)
        tn(n, "{0} heart left.", "{0} hearts left.", n)
      end

      # For the C key.
      def status
        return nil if !arcade? or @hearts == nil
        hearts_left(@hearts)
      end
    end
    @lost = 0
  end

  # Neil's game: a memento appears, is picked up and is delivered. The game shows that with pictures and sounds.
  module MementoNews
    extend Words

    class << self
      def tick
        if !Dangers.arcade?
          @map = nil
          return
        end
        given = $game_switches[52] == true
        got = $game_switches[53] == true
        done = $game_switches[55] == true
        if @map != $game_map.map_id
          @map = $game_map.map_id
          @name = k("Memento")
        else
          if given and !@given
            event = World.events.find { |one| World.alive?(one) and World.commands(one).any? { |c| c.code == 117 and c.parameters[0] == 43 } }
            if event
              kind, name = Info.classify(event)
              @name = name if name
              at = [event.x, event.y]
              say(at == World.here ? tf("{0} appeared, right here.", t(@name)) : tf("{0} appeared, {1}.", t(@name), World.offset(World.here, at)))
            end
          end
          say(tf("{0} picked up. Now take it to the square where a memento is delivered.", t(@name))) if got and !@got
          say(tf("{0} delivered.", t(@name))) if done and !@done
        end
        @given = given
        @got = got
        @done = done
      end

      def say(text)
        Voice.say(text)
        Dangers.let_speak(text, text, true)
      end
    end
  end
end

MoonAccess.on_install("dangers") do
  MoonAccess::Dangers::WALK = ::Game_Character.instance_method(:update)
end
MoonAccess.on_tick("dangers") { MoonAccess::Dangers.tick }
MoonAccess.on_tick("mementos") { MoonAccess::MementoNews.tick }

MoonAccess.on_install("a fair chance") do
  class ::Game_Event
    alias moon_fair_start start
    def start
      moon_fair_start if !MoonAccess.guard("a fair chance") { MoonAccess::Dangers.spared?(self) }
    end
  end
end

MoonAccess.on_install("held shots") do
  class ::Interpreter
    alias moon_held_202 command_202
    def command_202
      return true if MoonAccess::Dangers.putting?(@parameters)
      moon_held_202
    end

    alias moon_drawn_122 command_122
    def command_122
      result = moon_drawn_122
      MoonAccess.guard("booby trap") { MoonAccess::Dangers::Throwers.drawn(@event_id) } if @parameters[0] == 47 and MoonAccess::Dangers::Throwers.here?
      result
    end

    alias moon_down_123 command_123
    def command_123
      return false if @event_id > 0 and MoonAccess::Dangers.stays_down?(@event_id, @parameters[0]) and @parameters[1] == 1 # asked again next frame
      moon_down_123
    end

    alias moon_held_209 command_209
    def command_209
      MoonAccess.guard("thrown back") { MoonAccess::Dangers.thrown_back(@event_id, @parameters[1]) } if @parameters[0] == -1
      return true if MoonAccess::Dangers.sending?(@parameters[0])
      moon_held_209
    end
  end
end
