using System;
using System.Collections.Generic;
using System.Drawing;

namespace DeskMadeline
{
    /// <summary>
    /// Turns one nav step into a plan of named moves, by audition: candidate plans are
    /// laid out in style order -- with an occasional flourish promoted to the front --
    /// and each is rehearsed on a ghost until one actually works. What she performs is
    /// therefore always both idiomatic (the vocabulary is the plan) and possible (the
    /// rehearsal is the same physics). Plans containing a dash are never offered where
    /// a dash could move a window, and never through a pufferfish.
    /// </summary>
    internal static class IdlePlanner
    {
        /// <summary>
        /// Why the last PlanStep returned null, for the diary: "no plan survived" hides
        /// the difference between physics refusing and a rule refusing, and only one of
        /// those is worth a bisect.
        /// </summary>
        internal static string LastRefusal;

        /// <summary>
        /// Plan the given step from the player's current state. Returns null when no
        /// candidate survives rehearsal -- which is an answer, not a failure to answer.
        /// </summary>
        public static List<Move> PlanStep(in IdleContext ctx, List<NavSeg> segs,
            NavStep step, Random rng)
        {
            Player p = ctx.Player;
            if (step.Seg >= segs.Count) return null;
            NavSeg seg = segs[step.Seg];
            bool dashOk = !ctx.WindowsReactToDash && !NearAPuffer(ctx, p.Pos, seg);
            bool flair = dashOk && rng.NextDouble() < .45;
            // Whether this plan's summit ladder finishes with a climb jump over the
            // lip -- when the tank allows -- or the quiet crawl. Rolled per plan.
            int lip = rng.NextDouble() < .5 ? 1 : 0;

            // Arriving on an adjacent run at the same height counts: window chrome
            // splits one top into segments a pixel apart, and a lip-pop lands where it
            // lands -- the next step replans from there and crosses the divider.
            bool Accept(Player g) =>
                g.onGround && g.Pos.Y <= seg.Y + 6f && g.Pos.Y >= seg.Y - 10f &&
                g.Pos.X >= seg.L - 45f && g.Pos.X <= seg.R + 45f;

            var candidates = new List<List<Move>>();
            switch (step.Move)
            {
                case IdleNav.MoveWalk:
                {
                    float span = Math.Abs(step.X - p.Pos.X);
                    int dir = step.X > p.Pos.X ? 1 : -1;
                    if (flair && span > 220f)
                        // Ultra terrain: a long clear run from a standing start. The
                        // rehearsal is the corridor check -- a ghost that bonks anything
                        // simply fails the audition. The chain stops launching near the
                        // step's end so she lands on her mark instead of sailing past it.
                        candidates.Add(new List<Move>
                        {
                            IdleMoves.Of(MoveKind.Ultra, dir: dir, x: step.X),
                            IdleMoves.Of(MoveKind.WalkTo, x: step.X),
                        });
                    if (flair && span > 180f)
                    {
                        // The long flat stretch is what the tech is for.
                        MoveKind t = rng.Next(3) switch
                        { 0 => MoveKind.Super, 1 => MoveKind.Hyper, _ => MoveKind.Wavedash };
                        candidates.Add(new List<Move>
                        {
                            IdleMoves.Of(t, dir: dir, at: 6),
                            IdleMoves.Of(MoveKind.WalkTo, x: step.X),
                        });
                    }
                    candidates.Add(new List<Move> { IdleMoves.Of(MoveKind.WalkTo, x: step.X) });
                    // A step of fifteen to twenty-four pixels is past the walking hop:
                    // the running-jump variant covers it, and the roll picks whichever
                    // rehearses.
                    candidates.Add(new List<Move>
                    {
                        IdleMoves.Of(MoveKind.RunningJump, dir: dir, hold: 12),
                        IdleMoves.Of(MoveKind.WalkTo, x: step.X),
                    });
                    break;
                }

                case IdleNav.MoveDrop:
                {
                    int dir = step.X > p.Pos.X ? 1 : -1;
                    // The flourish first when the roll favours it: hop off the ledge,
                    // dash down the diagonal, and land boosted on the top below -- the
                    // ultra, in its natural habitat. The plain walk-off always auditions.
                    if (flair)
                    {
                        candidates.Add(new List<Move>
                        { IdleMoves.Of(MoveKind.Ultra, dir: dir, grab: true) });
                        // And where the top below runs on, the boosted landing jumps
                        // straight into the next ultra: the chain, brought to a stop.
                        candidates.Add(new List<Move>
                        {
                            IdleMoves.Of(MoveKind.Ultra, dir: dir, hold: 110),
                            IdleMoves.Of(MoveKind.Settle),
                        });
                    }
                    candidates.Add(new List<Move> { IdleMoves.Of(MoveKind.DropOff, dir: dir) });
                    break;
                }

                case IdleNav.MoveClimb:
                {
                    // step.X is a touch inside the face; recover the face and the approach.
                    int side = step.Dir;                    // face approached from this side
                    float face = step.X - side * 2f;
                    float height = p.Pos.Y - seg.Y;
                    int climbFrames = (int)(height / 45f * 60f) + 30;
                    var walk = IdleMoves.Of(MoveKind.WalkTo, x: face - side * 12f);
                    var jumpGrab = IdleMoves.Of(MoveKind.RunningJump, dir: side, hold: 10, grab: true);

                    // A chimney beside the face makes the flashier and faster ascent.
                    bool chimney = WallBeside(ctx, face, -side, seg.Y, p.Pos.Y);
                    if (chimney && height > 60f)
                        candidates.Add(ChimneyPlan(walk, jumpGrab, side, height, seg.Y));
                    if (flair && height > 50f && height < 150f)
                        candidates.Add(new List<Move>
                        {
                            IdleMoves.Of(MoveKind.WalkTo, x: face - side * 6f),
                            IdleMoves.Of(MoveKind.Wallbounce, dir: side, at: 15),
                            IdleMoves.Of(MoveKind.ClimbOverLip, dir: side),
                        });
                    // The cornerboost: a low face taken at full speed. An extended super
                    // from a run-up meets the face still rising with the lip just under
                    // her feet, and the climb jump there keeps the retained dash speed
                    // over the top. The run-up scales with the lip's height -- the
                    // super's arc measured on the ghost: about 2.6px back per px up --
                    // and the higher lips take the jump + up-diagonal dash instead.
                    if (dashOk && height >= 6f && height <= 34f)
                    {
                        float runUp = 2.6f * height + 14f;
                        foreach (float off in new[] { 0f, -4f, 4f })
                            candidates.Add(new List<Move>
                            {
                                IdleMoves.Of(MoveKind.WalkTo, x: face - side * (Player.HitHalfWidth + runUp + off)),
                                IdleMoves.Of(MoveKind.Settle),
                                IdleMoves.Of(MoveKind.Cornerboost, dir: side, x: seg.Y, at: 1, hold: 12),
                                IdleMoves.Of(MoveKind.Settle),
                            });
                    }
                    else if (dashOk && flair && height > 34f && height <= 52f)
                    {
                        foreach (float runUp in new[] { 32f, 36f, 40f })
                            foreach (int dashAt in new[] { 2, 8 })
                                candidates.Add(new List<Move>
                                {
                                    IdleMoves.Of(MoveKind.WalkTo, x: face - side * (Player.HitHalfWidth + runUp)),
                                    IdleMoves.Of(MoveKind.Settle),
                                    IdleMoves.Of(MoveKind.Cornerboost, dir: side, x: seg.Y, at: 0, hold: dashAt),
                                    IdleMoves.Of(MoveKind.Settle),
                                });
                    }
                    if (height <= 120f)
                        candidates.Add(new List<Move>
                        {
                            walk, jumpGrab,
                            IdleMoves.Of(MoveKind.ClimbUp, dir: side, hold: climbFrames),
                            IdleMoves.Of(MoveKind.ClimbOverLip, dir: side),
                        });
                    // And the humble version that works under an overhang: walk to the
                    // face and grab it from standing, no jump arc to get cut.
                    if (height <= 120f)
                        candidates.Add(new List<Move>
                        {
                            IdleMoves.Of(MoveKind.WalkTo, x: face - side * 5f),
                            IdleMoves.Of(MoveKind.ClimbUp, dir: side, hold: climbFrames + 20),
                            IdleMoves.Of(MoveKind.ClimbOverLip, dir: side),
                        });
                    // The wall ladder covers any height the tank cannot: climb while it
                    // lasts, then the free wall-jump cadence, ending by jumping the lip.
                    candidates.Add(new List<Move> { walk, jumpGrab,
                        IdleMoves.Of(MoveKind.WallLadder, dir: side, x: seg.Y - 6f, hold: lip) });
                    // And for faces that hang -- a floating window, or one whose lower
                    // half is buried behind the window she stands on -- the running grab
                    // flies under the wall, so the ladder starts itself with a vertical
                    // hop from just beside the column.
                    candidates.Add(new List<Move>
                    {
                        IdleMoves.Of(MoveKind.WalkTo, x: face - side * 5f),
                        IdleMoves.Of(MoveKind.WallLadder, dir: side, x: seg.Y - 6f, hold: lip),
                    });
                    // A facing wall along part of the climb invites kicking across it:
                    // the kick-styled ladders audition too, and the roll decides whether
                    // today's ascent is neutral hops or wall jumps.
                    if (PartialWallBeside(ctx, face, -side, seg.Y, p.Pos.Y))
                    {
                        candidates.Add(new List<Move> { walk, jumpGrab,
                            IdleMoves.Of(MoveKind.WallLadder, dir: side, x: seg.Y - 6f,
                                hold: lip, grab: true) });
                        candidates.Add(new List<Move>
                        {
                            IdleMoves.Of(MoveKind.WalkTo, x: face - side * 5f),
                            IdleMoves.Of(MoveKind.WallLadder, dir: side, x: seg.Y - 6f,
                                hold: lip, grab: true),
                        });
                    }
                    break;
                }

                case IdleNav.MoveDash:
                {
                    if (!dashOk)
                    {
                        LastRefusal = ctx.WindowsReactToDash
                            ? "dashing is off by window rules"
                            : "a puffer floats too near to dash";
                        return null;
                    }
                    int side = step.Dir;
                    float face = step.X + side * 8f;
                    // The same reach, several hands: dash timings and the diagonal are
                    // separate auditions, and the roll at the end picks among survivors.
                    foreach (int at in new[] { 14, 12, 17 })
                        candidates.Add(new List<Move>
                        {
                            IdleMoves.Of(MoveKind.WalkTo, x: step.X),
                            IdleMoves.Of(MoveKind.Settle),
                            IdleMoves.Of(MoveKind.UpDashGrab, dir: side, at: at),
                            IdleMoves.Of(MoveKind.WallLadder, dir: side, x: seg.Y - 6f, hold: lip),
                        });
                    candidates.Add(new List<Move>
                    {
                        IdleMoves.Of(MoveKind.WalkTo, x: step.X - side * 14f),
                        IdleMoves.Of(MoveKind.Settle),
                        IdleMoves.Of(MoveKind.DiagDashGrab, dir: side, at: 12),
                        IdleMoves.Of(MoveKind.WallLadder, dir: side, x: seg.Y - 6f, hold: lip),
                    });
                    // The wallbounce is not mere flair here: it reaches thirty pixels
                    // past the up-dash, and half the desk''s hanging faces live in that
                    // band. Flair only decides whether it auditions first or second.
                    var bounce = new List<Move>
                    {
                        IdleMoves.Of(MoveKind.WalkTo, x: face - side * 6f),
                        IdleMoves.Of(MoveKind.Wallbounce, dir: side, at: 15),
                        IdleMoves.Of(MoveKind.WallLadder, dir: side, x: seg.Y - 6f, hold: lip),
                    };
                    if (flair) candidates.Insert(0, bounce);
                    else candidates.Add(bounce);
                    break;
                }

                case IdleNav.MoveLeap:
                {
                    // step.X is inside the assist wall; the crossing is on the leap side.
                    int leap = step.Dir;
                    float wallFace = step.X + leap * 2f;
                    // How far across decides the crossing: a kick clears a chimney, a
                    // wider gap takes the mid-air dash.
                    float across = leap > 0
                        ? seg.Solid.Left - wallFace : wallFace - seg.Solid.Right;
                    bool wide = across > 55f;
                    if (wide && !dashOk) return null;
                    // The wide crossing comes in two hands -- straight across, and the
                    // up-diagonal that trades reach for height -- and each auditions.
                    var crossings = new List<Move>();
                    if (wide)
                    {
                        crossings.Add(IdleMoves.Of(MoveKind.DashAcross, dir: leap, at: 8));
                        crossings.Add(IdleMoves.Of(MoveKind.DashAcross, dir: leap, at: 8,
                            hold: -1));
                    }
                    else crossings.Add(IdleMoves.Of(MoveKind.ChimneyKick, dir: leap));
                    // How the wall is boarded: one that hangs above the jump-grab takes
                    // the dash catch instead.
                    float wallB = float.MinValue;
                    foreach (Solid so in ctx.Solids)
                        if (so.L - 1f <= step.X && so.R + 1f >= step.X &&
                            so.B - so.T > 20f && so.T < p.Pos.Y - 20f)
                            wallB = Math.Max(wallB, Math.Min(so.B, p.Pos.Y));
                    bool hangs = wallB < p.Pos.Y - 36f;
                    foreach (Move crossing in crossings)
                    {
                        if (!hangs)
                            candidates.Add(new List<Move>
                            {
                                IdleMoves.Of(MoveKind.WalkTo, x: wallFace + leap * 10f),
                                IdleMoves.Of(MoveKind.RunningJump, dir: -leap, hold: 10, grab: true),
                                IdleMoves.Of(MoveKind.WallLadder, dir: -leap, x: step.Arg),
                                crossing,
                                IdleMoves.Of(MoveKind.WallLadder, dir: leap, x: seg.Y - 6f, hold: lip),
                            });
                        if (dashOk && hangs)
                            candidates.Add(new List<Move>
                            {
                                IdleMoves.Of(MoveKind.WalkTo, x: wallFace + leap * 8f),
                                IdleMoves.Of(MoveKind.Settle),
                                IdleMoves.Of(MoveKind.UpDashGrab, dir: -leap, at: 14),
                                IdleMoves.Of(MoveKind.WallLadder, dir: -leap, x: step.Arg),
                                crossing,
                                IdleMoves.Of(MoveKind.WallLadder, dir: leap, x: seg.Y - 6f, hold: lip),
                            });
                    }
                    break;
                }
            }

            // Audition everything; roll among the survivors. First-survivor order made
            // her reliable but repetitive -- the same wall got the same ascent forever.
            var survivors = new List<List<Move>>();
            foreach (List<Move> plan in candidates)
                if (IdleMoves.Rehearse(ctx.Player, plan, Accept, 2600, out _, out _, out _))
                    survivors.Add(plan);
            if (survivors.Count == 0)
            {
                LastRefusal = candidates.Count == 0
                    ? "no candidate offered"
                    : candidates.Count + " candidates rehearsed, none survived";
                return null;
            }
            LastRefusal = null;
            // A flair roll means she is showing off: when any tech plan survived, it
            // usually takes the stage over the plain ones.
            if (flair && rng.NextDouble() < .7)
            {
                var flashy = survivors.FindAll(IsFlashy);
                if (flashy.Count > 0) return flashy[rng.Next(flashy.Count)];
            }
            return survivors[rng.Next(survivors.Count)];
        }

        /// <summary>Whether a plan performs real tech rather than walking and climbing.</summary>
        internal static bool IsFlashy(List<Move> plan)
        {
            foreach (Move m in plan)
                switch (m.Kind)
                {
                    case MoveKind.Ultra:
                    case MoveKind.Cornerboost:
                    case MoveKind.Super:
                    case MoveKind.Hyper:
                    case MoveKind.Wavedash:
                    case MoveKind.Wallbounce:
                    case MoveKind.DreamHyper:
                        return true;
                }
            return false;
        }

        /// <summary>Alternating kicks up a chimney, ending over the target's lip.</summary>
        static List<Move> ChimneyPlan(Move walk, Move jumpGrab, int side, float height,
            float topY)
        {
            var plan = new List<Move> { walk, jumpGrab,
                IdleMoves.Of(MoveKind.ClimbUp, dir: side, hold: 40) };
            int kicks = Math.Max(2, (int)(height / 45f) + 2);
            int on = side;
            for (int i = 0; i < kicks; i++)
            {
                plan.Add(IdleMoves.Of(MoveKind.ChimneyKick, dir: -on));
                on = -on;
            }
            // Whichever wall she ends on, the ladder finishes the height and jumps the
            // lip; the rehearsal keeps only versions that top out on the target.
            plan.Add(IdleMoves.Of(MoveKind.WallLadder, dir: on, x: topY - 6f));
            return plan;
        }

        /// <summary>A second wall within kick reach of the face, spanning the climb.</summary>
        static bool WallBeside(in IdleContext ctx, float face, int dir, float topY, float bottomY)
        {
            float l = Math.Min(face + dir * 12f, face + dir * 50f);
            float r = Math.Max(face + dir * 12f, face + dir * 50f);
            foreach (Solid s in ctx.Solids)
            {
                if (s.R <= l || s.L >= r) continue;
                if (s.T > topY + 20f || s.B < bottomY - 20f) continue;
                return true;
            }
            return false;
        }

        /// <summary>A second wall within kick reach along at least part of the climb.</summary>
        static bool PartialWallBeside(in IdleContext ctx, float face, int dir,
            float topY, float bottomY)
        {
            float l = Math.Min(face + dir * 12f, face + dir * 50f);
            float r = Math.Max(face + dir * 12f, face + dir * 50f);
            foreach (Solid s in ctx.Solids)
            {
                if (s.R <= l || s.L >= r) continue;
                if (Math.Min(s.B, bottomY) - Math.Max(s.T, topY) >= 40f) return true;
            }
            return false;
        }

        static bool NearAPuffer(in IdleContext ctx, PointF from, NavSeg to)
        {
            foreach (Puffer puffer in ctx.Puffers)
            {
                if (puffer.Removed) continue;
                float midX = (from.X + Math.Clamp((to.L + to.R) / 2f, to.L, to.R)) / 2f;
                if (Math.Abs(puffer.Pos.X - midX) < 120f &&
                    puffer.Pos.Y > Math.Min(from.Y, to.Y) - 60f &&
                    puffer.Pos.Y < Math.Max(from.Y, to.Y) + 60f) return true;
            }
            return false;
        }
    }
}
