# Getting across the rounds of enemies: when to wait, when to go, and where to stand in between.
#
# The search looks through squares and time together: steps started within a given moment that never share
# a square with an enemy, to a later square of the way that no enemy visits. A person needs time to hear
# "Go" and press the key; the walker (F) needs none, for the mod holds the key itself. All times are frames.
module MoonAccess
  module Crossing
    # First and last moment the first step may begin after "Go", and the most a change of key may take; seconds.
    PACES = [[0.2, 0.9, 0.35], [0.25, 0.7, 0.25], [0.3, 0.6, 0.15], [0.35, 0.5, 0.1]]
    extend Words
    @explained_times = 0
    @waiting = @going = @exposed = false
    @stops = {}

    class Node
      attr_accessor :step, :before, :stop, :at, :dir, :count, :stops, :time, :late, :go, :leave

      def initialize(at, go, time, late)
        @at = at
        @go = go
        @time = time
        @late = late
        @dir = @count = @stops = 0
      end
    end

    # Steps, how many are left at each stop, the place on the way it ends at, when to say "Go".
    class Way
      attr_accessor :steps, :stops, :finish, :go
    end

    class Search
      attr_reader :done, :found, :best, :best_free

      # lag: how long the search itself will take; gaps that begin sooner would be gone when it is done.
      # ends: squares that end it, with their place on the way. any: every square will do that stays free long enough.
      def initialize(routes, from, ends, pace, window, may_stop, through, rest, any = false, lag = 0)
        @routes = routes
        @ends = ends
        @first, @latest, @change = pace
        @may_stop = may_stop
        @through = through
        @rest = rest
        @any = any
        @traffic = Dangers.traffic
        @born = Dangers.clock
        @walk = Crossing.step_time
        @waiting = {}
        @at = 0
        @left = 0
        @seen = {}
        @stood = {}
        @lane = {}
        @takes = {}
        @nodes = 0
        @best_free = 0
        free = @traffic.busy?(from, 0, 1) ? 0 : @traffic.free_until(from, 0)
        go = lead = Crossing.still_walking + lag # the step before this one has to end first
        while go <= lead + window and go + @latest + 2 < free
          push(Node.new(from, go, go + @first, go + @latest))
          go += 5
        end
      end

      def push(node)
        key = node.time + node.stops * 32
        key = @at if key < @at
        (@waiting[key] ||= []).push(node)
        @left += 1
      end

      def lane?(tile)
        known = @lane[tile]
        known == nil ? (@lane[tile] = Dangers.lane?(tile)) : known
      end

      def take(tile, d)
        key = [tile, d]
        return @takes[key] if @takes.has_key?(key)
        taken = @routes.take(tile, d)
        taken = Step.new(d, tile, taken) if taken != nil and !taken.is_a?(Step)
        taken = nil if taken and !taken.crosses.all? { |event| @through.include?(event) }
        taken = nil if taken and Dangers.spikes?(taken.on)
        @takes[key] = taken
      end

      # Goes on for so many squares, or seven thousandths of a second of this frame; true when it is over.
      def run(n)
        began = Time.now
        while n > 0 and !@done
          if @left == 0 or @nodes > 20000
            @done = true
            break
          end
          @at += 1 while @waiting[@at] == nil or @waiting[@at].empty?
          node = @waiting[@at].pop
          @left -= 1
          @nodes += 1
          n -= 1
          look(node)
          if n % 10 == 0
            now = Time.now
            break if (now.to_i - began.to_i) * 1000000 + now.usec - began.usec > 7000
          end
        end
        @done
      end

      def look(n)
        if n.step and !n.stop and @ends[n.at] and (@rest <= 0 or !lane?(n.at) or @traffic.free_until(n.at, n.time) > n.late + @rest)
          @found = result(n, @ends[n.at])
          @done = true
          return
        end
        if @any and n.stop
          @found = result(n.before, -1)
          @done = true
          return
        end
        for d in World::DIRS
          s = take(n.at, d)
          next if s == nil
          # A safe square that is not further on the way only leads back to waiting, unless it is a niche beside a round.
          next if !@ends[s.to] and !lane?(s.to) and !(@may_stop and lane?(n.at))
          time, late = Crossing.arrive(s, d, n.dir, n.time, n.late, n.count, @change, @walk, @traffic)
          next if time == nil or n.count >= 40
          key = [s.to, d, time / 5, (late - time) / 6]
          next if @seen[key]
          @seen[key] = true
          node = Node.new(s.to, n.go, time, late)
          node.step = s
          node.before = n
          node.dir = d
          node.count = n.count + 1
          node.stops = n.stops
          push(node)
        end
        return if !@may_stop or n.step == nil or n.stop or n.stops >= 8
        free = @traffic.free_until(n.at, n.time)
        if @any and free > @best_free
          @best_free = free
          @best = result(n, -1)
        end
        return if @any and free < n.late + 2.5 * Dangers.rate
        start = ((n.late + (Walker.on ? 1 : 0.3 * Dangers.rate)) / 4.0).ceil * 4
        stop = free - @latest - 4
        key = [n.at, free]
        stop = [stop, @stood[key] - 4].min if @stood[key]
        return if start >= stop
        @stood[key] = start
        while start < stop
          node = Node.new(n.at, n.go, start + @first, start + @latest)
          node.before = n
          node.stop = true
          node.stops = n.stops + 1
          node.leave = start
          push(node)
          start += 6
        end
      end

      def result(node, finish)
        way = Way.new
        way.finish = finish
        way.go = @born + node.go
        way.steps = []
        way.stops = []
        at = node
        while at.before
          at.stop ? way.stops.push(way.steps.size) : way.steps.unshift(at.step)
          at = at.before
        end
        way
      end
    end

    class << self
      attr_reader :waiting, :going, :exposed, :gos, :over

      def passing
        t("Waiting for an enemy to pass.")
      end

      attr_accessor :no_gaps # for the test: gaps among the enemies close just before "Go"
      attr_accessor :offered # for the test: F was offered

      # Frames one step takes: Game_Character#update_move goes 2 ** speed of the 128 parts of a square.
      def step_time
        (128.0 / 2 ** MoonAccess.iv($game_player, :@move_speed)).ceil
      end

      # Frames until the player stands on the square they are stepping onto.
      def still_walking
        p = $game_player
        far = (p.real_x - p.x * 128).abs + (p.real_y - p.y * 128).abs
        (far / 2.0 ** MoonAccess.iv(p, :@move_speed)).ceil
      end

      # The first and last moment the player can be on the next square, or nil when an enemy may be met there.
      def arrive(s, d, before, time, late, count, change, walk, traffic)
        turn = (before != 0 and before != d)
        spare = Walker.on ? 2 : 3
        if turn
          late += change
          return nil if traffic.busy?(s.from, time - spare, late + spare) # still here while the keys change
        end
        long = s.carries? ? 3 * walk : walk
        return nil if traffic.busy?(s.to, time - spare, late + long + spare)
        return nil if s.on != s.from and s.carries? and traffic.busy?(s.on, time - spare, late + long + spare)
        [time + long, late + long]
      end

      def reset
        @waiting = @going = false
        @stops = {}
        @found = @search = @walker = @news_since = nil
        @pace = @held = 0
        @tried = false
        @look_at = 0
        @wait_since = Dangers.clock
        @exposed = @over = false
        @speed = Settings.speed
      end

      # Set off, or a new way: must the player wait first? Left among the enemies, after a hit or off the way, they get
      # out from here in the same careful way; where a new way starts beside a round, tick finds that out and says so.
      def set_out(path, tile, fresh = true)
        reset
        return if !Dangers.action? or path == nil or path.empty?
        return @waiting = true if Dangers::Throwers.state != nil
        @exposed = Dangers.lane?(tile)
        @waiting = (@exposed or (fresh and (gate(path) == 0 or !Dangers.settled?)))
      end

      # Somebody else holds the keys now: what was worked out for the other one's timing does not count any more.
      def new_walker
        return if !Dangers.action? or Guide.path == nil
        @found = @search = nil
        if @waiting
          @pace = 0
          @tried = false
          @wait_since = Dangers.clock
        elsif @going and Dangers.lane?(World.here)
          Guide.replan
        end
      end

      # How long the player has waited, for a way planned anew meanwhile: nil when they are not waiting.
      def keep(old = nil)
        return @waiting ? [@wait_since, @pace, @tried] : nil if old == nil
        return false if !@exposed and gate(Guide.path) != 0
        @waiting = true
        @wait_since, @pace, @tried = old
        true
      end

      # Steps to where the player has to stand and wait, or not above 0.
      def next_wait(path)
        return -1 if !Dangers.action?
        path.each_index do |i|
          return i + 1 if i < path.size - 1 and Dangers::Throwers.sets_off?(path[i].to)
        end
        at = gate(path)
        stop = @stops.nil? || @stops.empty? ? 0 : path.size - @stops.keys.max
        stop > 0 && (at <= 0 || stop < at) ? stop : at
      end

      # Speech about enemies stands back while a crossing is timed.
      def timing?
        Guide.on and (@waiting or @going)
      end

      def waited
        (Dangers.clock - @wait_since) / Dangers.rate
      end

      # How many steps to where an enemy's round begins to cross the way; -1 if none does.
      def gate(path)
        path.each_index do |i|
          s = path[i]
          return i if !Dangers.lane?(s.from) and (Dangers.lane?(s.on) or Dangers.lane?(s.to))
        end
        -1
      end

      def pace
        return [0, 2, 0] if Walker.on
        PACES[@pace].collect { |t| (t * Dangers.rate).to_i }
      end

      def look_for(window, lag = 0, as = nil)
        path = Guide.path
        ends = {}
        lane = @exposed
        path.each_index do |i|
          s = path[i]
          lane ||= (Dangers.lane?(s.on) or Dangers.lane?(s.to))
          if !Dangers.lane?(s.to) or i == path.size - 1
            ends[s.to] = i
            break if lane and ends.size > 12
          end
        end
        w = waited
        want = w < 6 ? 0 : w < 11 ? 1 : w < 16 ? 2 : 3
        @pace = want if want > @pace
        @found = nil
        @found_for = path.size
        Dangers.hold(ahead(path), @held) if @held.to_i > 0 and window > 0 # they stay away until "Go", and then as long as planned
        World.fresh
        through = []
        path.each { |s| through += s.crosses }
        Search.new(Guide.routes, World.here, ends, as || pace, window, (@exposed or w > 2), through, @pace == 3 ? 0 : (w < 4 ? 5 : 2.5) * Dangers.rate, false, lag)
      end

      # The squares up to the first safe one behind the enemies' rounds.
      def ahead(path)
        tiles = []
        lane = @exposed
        for s in path
          if Dangers.lane?(s.on) or Dangers.lane?(s.to)
            lane = true
          elsif lane
            break
          end
          tiles.push(s.to)
        end
        tiles
      end

      # No start was found: is there a shot that can be held back? A person's gap is fair down to pace 1.
      def hold_one
        @held ||= 0
        return false if !Settings.on?("holdshots") or @held >= 3 or waited < 3 or !(Walker.on or @pace >= 2 or @held > 0)
        return false if @held > 0 and Dangers.clock - @held_at < 0.7 * Dangers.rate
        return false if !Dangers.hold(ahead(Guide.path), @held + 1)
        @held += 1
        @held_at = Dangers.clock
        @pace = 0
        @tried = false
        @wait_since = Dangers.clock - (3 * Dangers.rate).to_i
        MoonAccess.log("[Crossing] no way between the shots at #{World.here.inspect}: #{@held} held back") if MoonAccess.tests
        if !@told_held and !@exposed
          @told_held = true
          text = t("No safe gap between the shots here. The mod holds one back for you.")
          Guide.say(text)
          @look_at = Dangers.clock + (Lang.seconds(text) * 40).to_i # to be heard before "Go"
        end
        true
      end

      def free_now?
        search = look_for(0)
        search.run(300)
        @found = search.found
        @found != nil
      end

      # Called when a step of the way is done; true when the player has to stand here. over: the enemies are behind them.
      def advanced(path)
        @over = false
        return false if !Dangers.action?
        stop = @stops.delete(path.size)
        if Dangers::Throwers.state != nil
          hold_still
          return true
        end
        if stop or gate(path) == 0
          @waiting = true
          @going = false
          @wait_since = Dangers.clock
          @found = @search = nil
          @tried = false
          @look_at = 0
          @exposed = Dangers.lane?(World.here)
          @pace = @held = 0 if !@exposed
          if @exposed or !free_now?
            if Walker.on
              Guide.say(passing) if !@exposed
            elsif @explained or @exposed
              Guide.say(t("Wait."), @exposed)
            else
              @explained = true
              text = t("Wait. An enemy crosses the way ahead. No enemy comes to this square, and you will hear Go when there is time.")
              Guide.say(text)
              Voice.explains(text) { @explained = false } if (@explained_times += 1) < 4
            end
          end
          return true
        end
        @exposed = false
        @over = (@going and @stops.empty? and !Dangers.lane?(World.here))
        false
      end

      # On the column of a booby trap: stand until it is known which row the thing comes down, and until it is past.
      def hold_still
        @waiting = true
        @going = @exposed = false
        @wait_since = Dangers.clock
        @found = @search = nil
        @tried = false
        Guide.say(t("Wait."), true, true)
      end

      # True while one is coming.
      def thrown?(clock)
        state = Dangers::Throwers.state
        return false if state == nil
        return true if $game_player.moving?
        if state == :wait
          hold_still if !@waiting
        elsif !@going or clock > @go_until
          to, d = Dangers::Throwers.aside
          rest = to && Routes.new(to).path(Guide.goal.stand)
          if rest
            Guide.path = [Step.new(d, World.here, to)] + rest
            @stops = {}
            started
          end
        end
        true
      end

      def go(way)
        path = Guide.path
        rest = way.finish < 0 ? [] : (path[way.finish + 1..-1] || [])
        steps = way.steps + rest
        Guide.path = steps
        @stops = {}
        way.stops.each { |n| @stops[n + rest.size] = true }
        started
      end

      def started
        @waiting = false
        @going = true
        @found = @search = @walker = nil
        @tried = false
        @go_at = Dangers.clock
        @go_until = @go_at + ((PACES[@pace][1] + 0.1) * Dangers.rate).to_i
        @gos = (@gos || 0) + 1
        Guide.walk_on
        @gos_over_news = (@gos_over_news || 0) + 1 if Voice.news? and !@exposed
        MoonAccess.log("[Crossing] go from #{World.here.inspect}, #{Guide.path.size} steps, stops at #{@stops.keys.sort.inspect}, pace #{@pace}#{@exposed ? ', exposed' : ''}") if MoonAccess.tests
        Guide.say(tf("Go {0}.", World.toward(Guide.path[0].dir)), true, true)
      end

      def passed
        @going = @over = false
      end

      # Every frame while the guide is on.
      def tick
        path = Guide.path
        return if !Dangers.action? or path == nil or path.empty?
        clock = Dangers.clock
        return if thrown?(clock) or (@waiting and !Dangers.settled?)
        return if clock < @look_at
        # An enemy found only now comes to this square. Not only while waiting: the balls of map 129 start to roll when
        # the player is already in their way.
        @exposed ||= Dangers.lane?(World.here) if !@going
        if gate(path) != 0 and !@exposed
          @look_at = clock + 3
          if @waiting
            @waiting = false
            Guide.walk_on
            Guide.say(tf("Go. {0}", Guide.leg), false, true)
          end
          return
        end
        if !@waiting
          if !@going
            @waiting = true
            @wait_since = clock
            @pace = @held = 0
            @tried = false
            Guide.say(Walker.on ? passing : t("Wait.")) if !free_now?
          elsif clock > @go_until and !$game_player.moving? and !Walker.on
            @waiting = true
            @going = false
            @wait_since = clock
            @tried = false
            Guide.say(t("Wait."), false, true)
          end
          return
        end
        if @speed != Settings.speed
          # The speed was changed in the settings: long moments may do again.
          @speed = Settings.speed
          @pace = 0
          @wait_since = clock
          @tried = false
          @found = @search = nil
        end
        # "Go" has to be heard at once: on a safe square it waits until the news has been read. That time does not count
        # as waiting, for it would shorten the moment the player gets for the crossing; the wait before it does.
        if !@exposed and Voice.news?
          @news_since ||= clock
          return
        end
        if @news_since
          @wait_since += clock - [@news_since, @wait_since].max
          @news_since = nil
          @found = @search = nil
        end
        @found = @search = nil if @found_for != path.size
        if @found and clock >= @found.go
          # The rounds are known, so the way still holds, unless an enemy was made anew since.
          way = @found
          @found = nil
          return go(way) if !(@no_gaps and @exposed) and holds?(way)
        end
        if @found == nil
          if @search == nil
            @search_from = clock
            @search = look_for(Walker.on ? (3 * Dangers.rate).to_i : (6 * Dangers.rate).to_i, @lag || 0)
          end
          if @search.run(90)
            @lag = [clock - @search_from, (5 * Dangers.rate).to_i].min
            @found = @search.found
            @search = nil
            return if @found == nil and hold_one
            if @found == nil
              @tried = true if @pace == PACES.size - 1
              @pace += 1 if @pace < PACES.size - 1 and (Walker.on or waited > 3 * (@pace + 1))
            end
          end
        end
        if @pace == PACES.size - 1 and !@told_slower and !@exposed and @found == nil and !Walker.on and slower != ""
          @told_slower = true
          Guide.say(t("The gaps here are very short.") + slower)
        end
        return if @found and !@exposed and waited < 35
        if @exposed and clock >= (@flee_at || 0) and Dangers.traffic.busy?(World.here, 0, (1.1 * Dangers.rate).to_i)
          flee
        elsif (waited > 21 and @tried and @found == nil) or (waited > 35 and !@exposed)
          # Too short for a person's hands, but maybe not for auto-walk: look once more with its timing.
          walks = false
          if !Walker.on
            if @walker == nil or @walker_from != World.here
              @walker = look_for((6 * Dangers.rate).to_i, 0, [0, 2, 0])
              @walker_from = World.here
              @search = nil
            end
            return if !@walker.run(90)
            walks = (@walker.found != nil)
            @walker = nil
          end
          @offered = walks
          if Walker.on # a walk that may cost a hit is the player's to take
            Walker.hand_over(nil)
            Guide.offer = false
          end
          @waiting = @exposed = false
          @going = true
          @go_until = clock + 100000
          Guide.walk_on
          d = World.toward(path[0].dir)
          Guide.say(walks ? tf("The gaps here are too short to walk by hand. <F> walks you through.{0} Or go {1} when you think it is right. You may be hit once.", slower, d) :
            tf("The way is never free for long.{0} You may be hit once here. Listen, and go {1} when you think it is right.", slower, d))
        end
      end

      def slower
        Settings.speed <= 0.3 ? "" : t(" The mod settings, <M>, can slow this part down.")
      end

      def holds?(way)
        traffic = Dangers.traffic
        first, late, change = pace
        time = first
        before = 0
        way.steps.each_index do |i|
          break if way.stops.include?(way.steps.size - i) # from there on it is looked for again
          s = way.steps[i]
          time, late = arrive(s, s.dir, before, time, late, i, change, step_time, traffic)
          return false if time == nil
          before = s.dir
        end
        true
      end

      # An enemy comes to this square and there is no way through yet: on to one that stays free for a while.
      def flee
        World.fresh
        quick = Walker.on ? [0, 2, 0] : [0.3, 0.6, 0.1].collect { |t| (t * Dangers.rate).to_i }
        search = Search.new(Guide.routes, World.here, {}, quick, 0, true, [], 0, true)
        search.run(600)
        way = search.found
        way = search.best if way == nil and search.best_free > Dangers.traffic.free_until(World.here, 0) + 12
        rest = way && !way.steps.empty? ? Routes.new(way.steps[-1].to).path(Guide.goal.stand) : nil
        if rest == nil
          @flee_at = Dangers.clock + 4
          if Dangers.traffic.busy?(World.here, 0, (0.25 * Dangers.rate).to_i + 1) and Dangers.let_through
            MoonAccess.log("[Crossing] no way out at #{World.here.inspect}: let through") if MoonAccess.tests
            @waiting = @exposed = @going = false
            @found = @search = nil
            @stops = {}
            Guide.walk_on
            text = t("There is no safe gap here. No enemy can hurt you until the next safe square.")
            Guide.say(Walker.on ? text : text + " " + tf("Go. {0}", Guide.leg))
          end
          return
        end
        Guide.path = way.steps + rest
        @stops = {rest.size => true}
        started
      end
    end
  end
end
