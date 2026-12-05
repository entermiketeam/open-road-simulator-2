// ctsd is the offline companion tool of the crash-test simulator: it checks vehicle structure
// files before they go into the game and turns recorded test runs into readable reports.
// The game never needs it at runtime and nothing here talks to a network.
package main

import (
	"flag"
	"fmt"
	"math"
	"os"
	"sort"
	"text/tabwriter"

	"crashsim/ctsd/internal/structure"
	"crashsim/ctsd/internal/telemetry"
)

const usage = `ctsd - crash test simulator data tool

  ctsd validate [-hz 2000] <structure.json>...   check structure files (exit 1 on errors)
  ctsd report <telemetry.jsonl>                  detailed report of one test run
  ctsd compare <telemetry.jsonl>...              one line per run, side by side
`

func main() {
	if len(os.Args) < 2 {
		fmt.Fprint(os.Stderr, usage)
		os.Exit(2)
	}
	var err error
	switch os.Args[1] {
	case "validate":
		err = validate(os.Args[2:])
	case "report":
		err = report(os.Args[2:])
	case "compare":
		err = compare(os.Args[2:])
	default:
		fmt.Fprint(os.Stderr, usage)
		os.Exit(2)
	}
	if err != nil {
		fmt.Fprintln(os.Stderr, "ctsd:", err)
		os.Exit(1)
	}
}

func validate(args []string) error {
	fs := flag.NewFlagSet("validate", flag.ExitOnError)
	hz := fs.Float64("hz", 2000, "solver rate the structure must be stable at")
	fs.Parse(args)
	if fs.NArg() == 0 {
		return fmt.Errorf("validate: no files given")
	}
	failed := 0
	for _, path := range fs.Args() {
		f, err := structure.Load(path)
		if err != nil {
			return err
		}
		r := structure.Check(f, *hz)
		fmt.Printf("%s  (%s)\n", r.Name, path)
		fmt.Printf("  %d nodes, %d beams, %d triangles, %.1f kg, %d connected piece(s)\n", r.Nodes, r.Beams, r.Tris, r.Mass, r.Components)
		fmt.Printf("  size %.3f x %.3f x %.3f m (W x H x L), centre of mass at x %.3f, y %.3f, z %.3f\n",
			r.Max[0]-r.Min[0], r.Max[1]-r.Min[1], r.Max[2]-r.Min[2], r.CenterOfMass[0], r.CenterOfMass[1], r.CenterOfMass[2])
		fmt.Printf("  stability at %.0f Hz: worst ratio %.3f at node %q (limit 1.0)\n", *hz, r.WorstRatio, r.WorstNode)
		w := tabwriter.NewWriter(os.Stdout, 0, 0, 2, ' ', 0)
		fmt.Fprintln(w, "  part\tnodes\tmass, kg\tbeams\tattachments")
		for _, p := range r.Parts {
			fmt.Fprintf(w, "  %s\t%d\t%.1f\t%d\t%d\n", p.Name, p.Nodes, p.Mass, p.Beams, p.Attachments)
		}
		w.Flush()
		for _, m := range r.Warnings {
			fmt.Println("  warning:", m)
		}
		for _, m := range r.Errors {
			fmt.Println("  ERROR:", m)
		}
		if len(r.Errors) > 0 {
			failed++
		} else {
			fmt.Println("  ok")
		}
	}
	if failed > 0 {
		return fmt.Errorf("%d structure file(s) have errors", failed)
	}
	return nil
}

func kJ(j float64) string { return fmt.Sprintf("%.1f kJ", j/1000) }

func report(args []string) error {
	if len(args) != 1 {
		return fmt.Errorf("report: exactly one telemetry file expected")
	}
	r, err := telemetry.Load(args[0])
	if err != nil {
		return err
	}
	fmt.Printf("test %q at %.1f km/h, angle %.0f deg, solver %d Hz, recorded %.3f s\n", r.Test, r.Speed*3.6, r.AngleDeg, r.SolverHz, r.Duration)
	for i, b := range r.Bodies {
		fmt.Printf("\nbody %d: %s  (%.0f kg, %d nodes, %d beams)\n", i, b.Name, b.Mass, b.Nodes, b.Beams)
		fmt.Printf("  speed            %.1f -> %.1f km/h, largest velocity change %.1f km/h\n", b.StartSpeed*3.6, b.EndSpeed*3.6, b.DeltaV*3.6)
		fmt.Printf("  peak acceleration %.1f g (10 ms average) at t = %.3f s\n", b.PeakDecelG, b.PeakDecelAt)
		fmt.Printf("  bounding box      width %+.3f m, height %+.3f m, length %+.3f m\n", b.SizeChange[0], b.SizeChange[1], b.SizeChange[2])
		fmt.Printf("  travelled         %.2f m, broken beams %d\n", b.Displacement, b.BrokenBeams)
	}
	fmt.Printf("\nloads\n  peak force on obstacles %.0f kN, between bodies %.0f kN (t = %.3f s)\n", r.PeakObstacleForce/1000, r.PeakBodyForce/1000, r.PeakForceAt)
	total := r.Plastic + r.Damping + r.Contact + r.Rupture
	fmt.Printf("\nwhere the energy went (%s dissipated)\n", kJ(total))
	for _, e := range []struct {
		name string
		v    float64
	}{{"permanent deformation", r.Plastic}, {"structural damping", r.Damping}, {"contact and friction", r.Contact}, {"released by ruptures", r.Rupture}} {
		share := 0.0
		if total != 0 {
			share = e.v / total * 100
		}
		fmt.Printf("  %-22s %10s  %5.1f %%\n", e.name, kJ(e.v), share)
	}
	if r.HasSummary {
		if r.External != 0 {
			fmt.Printf("  work put in by moving obstacles %s\n", kJ(r.External))
		}
		fmt.Printf("  energy at start %s, left at end %s, unaccounted %.1f %%\n", kJ(r.StartEnergy), kJ(r.EndEnergy), r.EnergyError()*100)
		parts := append([]telemetry.Part(nil), r.Parts...)
		sort.SliceStable(parts, func(i, j int) bool { return parts[i].PlasticJ > parts[j].PlasticJ })
		fmt.Println("\ndamage by part")
		w := tabwriter.NewWriter(os.Stdout, 0, 0, 2, ' ', 0)
		fmt.Fprintln(w, "  body\tpart\tabsorbed\tbeams broken\tmounts broken\tstate")
		for _, p := range parts {
			state := "attached"
			if p.Detached {
				state = "DETACHED"
			} else if p.AttachmentsBroken > 0 {
				state = "loose"
			}
			if p.Attachments == 0 {
				state = "-"
			}
			fmt.Fprintf(w, "  %s\t%s\t%s\t%d / %d\t%d / %d\t%s\n", r.Bodies[p.Body].Name, p.Name, kJ(p.PlasticJ), p.BeamsBroken, p.Beams, p.AttachmentsBroken, p.Attachments, state)
		}
		w.Flush()
	} else {
		fmt.Println("  (no summary record: the run was not finished cleanly)")
	}
	return nil
}

func compare(args []string) error {
	if len(args) == 0 {
		return fmt.Errorf("compare: no files given")
	}
	w := tabwriter.NewWriter(os.Stdout, 0, 0, 2, ' ', tabwriter.AlignRight)
	fmt.Fprintln(w, "test\tkm/h\tpeak g\tobstacle kN\tbodies kN\tlength m\tplastic kJ\tbroken\tenergy err %\t")
	for _, path := range args {
		r, err := telemetry.Load(path)
		if err != nil {
			return err
		}
		b := r.Bodies[0]
		e := r.EnergyError() * 100
		errText := "n/a"
		if !math.IsNaN(e) {
			errText = fmt.Sprintf("%.1f", e)
		}
		fmt.Fprintf(w, "%s\t%.0f\t%.1f\t%.0f\t%.0f\t%+.3f\t%.1f\t%d\t%s\t\n", r.Test, r.Speed*3.6, b.PeakDecelG, r.PeakObstacleForce/1000, r.PeakBodyForce/1000, b.SizeChange[2], r.Plastic/1000, r.Breaks, errText)
	}
	return w.Flush()
}
