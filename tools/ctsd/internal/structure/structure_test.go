package structure

import (
	"strings"
	"testing"
)

func f64(v float64) *float64 { return &v }

func box() *File {
	f := &File{Schema: Schema, Name: "tetra"}
	pos := [][3]float64{{0, 0, 0}, {1, 0, 0}, {0, 1, 0}, {0, 0, 1}}
	ids := []string{"a", "b", "c", "d"}
	for i, p := range pos {
		f.Nodes = append(f.Nodes, Node{ID: ids[i], Pos: p, Mass: 10, Part: "body", Friction: 0.6})
	}
	for i := 0; i < 4; i++ {
		for j := i + 1; j < 4; j++ {
			f.Beams = append(f.Beams, Beam{A: ids[i], B: ids[j], K: 1e6, C: 100, YieldT: f64(1e4), YieldC: f64(1e4)})
		}
	}
	f.Triangles = [][3]string{{"a", "b", "c"}}
	return f
}

func TestCheckAcceptsSoundStructure(t *testing.T) {
	r := Check(box(), 2000)
	if len(r.Errors) != 0 {
		t.Fatalf("unexpected errors: %v", r.Errors)
	}
	if r.Mass != 40 || r.Components != 1 || r.Nodes != 4 || r.Beams != 6 {
		t.Fatalf("wrong measurements: %+v", r)
	}
	// 3 beams of 1e6 N/m on a 10 kg node: 2.5e-7*3e6/10 + 5e-4*300/10 = 0.09
	if r.WorstRatio < 0.089 || r.WorstRatio > 0.091 {
		t.Fatalf("stability ratio %v, want 0.09", r.WorstRatio)
	}
}

func TestCheckFlagsInstability(t *testing.T) {
	f := box()
	for i := range f.Beams {
		f.Beams[i].K = 5e7
	}
	r := Check(f, 2000)
	if r.UnstableNodes != 4 || len(r.Errors) == 0 || !strings.Contains(r.Errors[0], "stability") {
		t.Fatalf("instability not reported: %+v", r)
	}
	if again := Check(f, 20000); again.UnstableNodes != 0 {
		t.Fatalf("a 10x higher rate should be stable, ratio %v", again.WorstRatio)
	}
}

func TestCheckFlagsBrokenReferences(t *testing.T) {
	f := box()
	f.Beams = append(f.Beams, Beam{A: "a", B: "ghost", K: 1e6})
	f.Nodes = append(f.Nodes, Node{ID: "lonely", Mass: 1, Part: "body"}, Node{ID: "massless", Mass: 0, Part: "body"})
	f.Triangles = append(f.Triangles, [3]string{"a", "a", "b"})
	r := Check(f, 2000)
	joined := strings.Join(r.Errors, "\n")
	for _, want := range []string{"unknown node", `"lonely" has no beams`, "mass 0", "repeated node"} {
		if !strings.Contains(joined, want) {
			t.Errorf("missing error %q in:\n%s", want, joined)
		}
	}
	if r.Components < 2 {
		t.Errorf("loose node should form its own piece, got %d", r.Components)
	}
}
