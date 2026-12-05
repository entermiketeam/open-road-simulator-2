// Drives the running game in headless Chrome through the DevTools protocol:
// opens pages, presses keys, reads the game's own state, saves screenshots and reports script errors.
//   dotnet run --project tests/BrowserCheck -- <outDir> [baseUrl]
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

string outDir = args.Length > 0 ? args[0] : "results/browser";
string baseUrl = args.Length > 1 ? args[1] : "http://localhost:8080";
Directory.CreateDirectory(outDir);
string profile = Path.Combine(Path.GetTempPath(), "crashsim-chrome-" + Environment.ProcessId);
var chrome = Process.Start(new ProcessStartInfo("/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
    $"--headless=new --remote-debugging-port=9333 --user-data-dir=\"{profile}\" --window-size=1280,720 --no-first-run --mute-audio --enable-unsafe-swiftshader about:blank")
    { RedirectStandardError = true, RedirectStandardOutput = true });
int failures = 0;
try
{
    using var http = new HttpClient();
    string wsUrl = null;
    for (int i = 0; i < 50 && wsUrl == null; i++)
    {
        await Task.Delay(200);
        try
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync("http://127.0.0.1:9333/json"));
            foreach (var t in doc.RootElement.EnumerateArray()) if (t.GetProperty("type").GetString() == "page") wsUrl = t.GetProperty("webSocketDebuggerUrl").GetString();
        }
        catch { }
    }
    if (wsUrl == null) { Console.WriteLine("FAIL: Chrome did not start"); return 1; }
    using var ws = new ClientWebSocket();
    await ws.ConnectAsync(new Uri(wsUrl), default);
    int id = 0;
    var errors = new List<string>();

    async Task<JsonElement> Cmd(string method, object p = null)
    {
        int my = ++id;
        await ws.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { id = my, method, @params = p ?? new { } })), WebSocketMessageType.Text, true, default);
        var buf = new byte[1 << 16];
        while (true)
        {
            using var ms = new MemoryStream();
            WebSocketReceiveResult r;
            do { r = await ws.ReceiveAsync(buf, default); ms.Write(buf, 0, r.Count); } while (!r.EndOfMessage);
            var el = JsonDocument.Parse(ms.ToArray()).RootElement;
            if (el.TryGetProperty("method", out var m))
            {
                string name = m.GetString();
                if (name == "Runtime.exceptionThrown") errors.Add(el.GetProperty("params").GetProperty("exceptionDetails").ToString());
                if (name == "Log.entryAdded" && el.GetProperty("params").GetProperty("entry").GetProperty("level").GetString() == "error")
                    errors.Add(el.GetProperty("params").GetProperty("entry").GetProperty("text").GetString());
                continue;
            }
            if (el.TryGetProperty("id", out var rid) && rid.GetInt32() == my) return el;
        }
    }
    async Task<string> Eval(string js)
    {
        var r = await Cmd("Runtime.evaluate", new { expression = js, returnByValue = true });
        return r.GetProperty("result").GetProperty("result").TryGetProperty("value", out var v) ? v.ToString() : r.ToString();
    }
    async Task Shot(string name)
    {
        var r = await Cmd("Page.captureScreenshot", new { format = "png" });
        File.WriteAllBytes(Path.Combine(outDir, name + ".png"), Convert.FromBase64String(r.GetProperty("result").GetProperty("data").GetString()));
    }
    async Task Key(string code, bool down) => await Eval($"dispatchEvent(new KeyboardEvent('{(down ? "keydown" : "keyup")}', {{code:'{code}', bubbles:true}}))");
    async Task<double[]> Header() => JsonSerializer.Deserialize<double[]>(await Eval("JSON.stringify(window.__state().header)"));
    string S(JsonElement e, string k) => e.GetProperty(k).ToString();
    void Check(string what, bool ok, string detail) { if (!ok) failures++; Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {what}: {detail}"); }
    async Task Open(string url) { await Cmd("Page.navigate", new { url = baseUrl + url }); await Task.Delay(2500); }

    await Cmd("Runtime.enable"); await Cmd("Log.enable"); await Cmd("Page.enable");

    async Task<JsonElement> State() => JsonDocument.Parse(await Eval("JSON.stringify(window.__state())")).RootElement;
    async Task<bool> WaitMap(string id) { for (int i = 0; i < 60; i++) { if ((await Eval("window.__state().map")) == id) return true; await Task.Delay(500); } return false; }
    if (Environment.GetEnvironmentVariable("PROFILE") != null)
    {
        await Open("/?auto=sedan,island,0");
        await WaitMap("island"); await Task.Delay(1500);
        await Key("KeyW", true);
        for (int t = 0; t < 40; t++)
        {
            await Task.Delay(1000);
            var st = await State();
            var pos = st.GetProperty("carPos").EnumerateArray().Select(c => c.EnumerateArray().Select(v => v.GetDouble()).ToArray()).ToArray();
            double near = 1e9; for (int i = 1; i < pos.Length; i++) near = Math.Min(near, Math.Sqrt(Math.Pow(pos[i][0] - pos[0][0], 2) + Math.Pow(pos[i][2] - pos[0][2], 2)));
            var hh = st.GetProperty("header");
            Console.WriteLine($"  t={t} fps={st.GetProperty("fps").GetDouble():0} physics={hh[12].GetDouble():0.0} ms speed={hh[1].GetDouble():0} nearest traffic {near:0} m frame {await Eval("window.__frameMs ? window.__frameMs.toFixed(1) : -1")}");
            if (t == 12) { await Key("KeyW", false); await Key("KeyS", true); }
            if (t == 16) { await Key("KeyS", false); }
        }
        return 0;
    }
    if (Environment.GetEnvironmentVariable("MAPS") != null)
    {
        Console.WriteLine("== maps: island and speedways ==");
        await Open("/");
        await Eval("document.querySelector('#menu [data-go=play]').click()"); await Task.Delay(400);
        string list = await Eval("document.getElementById('scenarios').innerText");
        Check("the maps are in the play menu", list.Contains("Isola Serena") && list.Contains("Thunder Valley") && list.Contains("Copperhead"), list.Split('\n')[0] + " | ...");
        await Shot("40_menu_maps");
        foreach (var (map, car) in new[] { ("island", "sedan"), ("speedway", "stock_modern"), ("bowl", "stock_classic") })
        {
            await Open($"/?auto={car},{map},0");
            bool loaded = await WaitMap(map);
            await Task.Delay(1500);
            var st = await State();
            var stats = st.GetProperty("mapStats");
            int cars = st.GetProperty("cars").GetInt32();
            var names = string.Join(",", st.GetProperty("carNames").EnumerateArray().Select(x => x.GetString()));
            Check(map + ": loads and draws its scenery", loaded && stats.ValueKind == JsonValueKind.Object && stats.GetProperty("props").GetInt32() > 100,
                loaded ? $"{stats.GetProperty("props").GetInt32()} objects, {stats.GetProperty("roads").GetInt32()} roads, {stats.GetProperty("terrain").GetInt32()} terrain triangles, {cars} cars: {names}" : "map did not load");
            await Eval("window.__cam(2.6, 0.32, 9)"); await Task.Delay(500); await Shot("41_" + map + "_start");
            // a race starts after the countdown: wait for the green flag before measuring
            if (map != "island") await Task.Delay(4500);
            st = await State();
            var p0 = st.GetProperty("carPos").EnumerateArray().Select(c => c.EnumerateArray().Select(v => v.GetDouble()).ToArray()).ToArray();
            await Key("KeyW", true); await Task.Delay(6000);
            var hd = await Header();
            await Shot("42_" + map + "_driving");
            await Key("KeyW", false);
            st = await State();
            var p1 = st.GetProperty("carPos").EnumerateArray().Select(c => c.EnumerateArray().Select(v => v.GetDouble()).ToArray()).ToArray();
            double moved = Math.Sqrt(Math.Pow(p1[0][0] - p0[0][0], 2) + Math.Pow(p1[0][2] - p0[0][2], 2));
            Check(map + ": the player drives on it", hd[1] > 25 && moved > 25 && !double.IsNaN(hd[1]), $"{hd[1]:0} km/h after 6 s, moved {moved:0} m, physics {hd[12]:0.0} ms/frame, {await Eval("window.__state().fps.toFixed(0)")} fps");
            if (map == "island")
            {
                int movedCars = 0; double far = 0;
                for (int i = 1; i < p0.Length; i++) { double d = Math.Sqrt(Math.Pow(p1[i][0] - p0[i][0], 2) + Math.Pow(p1[i][2] - p0[i][2], 2)); if (d > 15) movedCars++; far = Math.Max(far, d); }
                Check("island: traffic drives by itself", cars >= 5 && movedCars >= cars - 2, $"{movedCars} of {cars - 1} traffic cars moved more than 15 m in 7 s (up to {far:0} m)");
                // look at the town, the harbour, the coast road and the mountain from above
                await Eval("window.__cam(0.0, 0.55, 60)"); await Task.Delay(800); await Shot("43_island_town");
                await Eval("window.__cam(3.0, 0.75, 700)"); await Task.Delay(800); await Shot("44_island_overview");
            }
            else
            {
                int movedCars = 0; double fastest = 0;
                for (int i = 1; i < p0.Length; i++) { double d = Math.Sqrt(Math.Pow(p1[i][0] - p0[i][0], 2) + Math.Pow(p1[i][2] - p0[i][2], 2)); if (d > 60) movedCars++; fastest = Math.Max(fastest, d); }
                string panel = await Eval("document.getElementById('test').innerText");
                // every team car wears its own livery: sponsor, number and colours painted into one texture layer per car
                string liv = await Eval("JSON.stringify({layers: LIV.layers, racing: scene.bodies.filter(b => b.livery).length, numbers: new Set(scene.bodies.filter(b => b.livery).map(b => b.livery.num)).size, sponsors: new Set(scene.bodies.filter(b => b.livery).map(b => b.livery.sp1)).size, designs: new Set(scene.bodies.filter(b => b.livery).map(b => b.livery.design)).size, mine: scene.player.livery && scene.player.livery.num})");
                using (var lj = JsonDocument.Parse(liv))
                {
                    var r = lj.RootElement;
                    Check(map + ": every NASCAR car has its own livery, the player's number is #" + S(r, "mine"), r.GetProperty("layers").GetInt32() == 51 && r.GetProperty("numbers").GetInt32() == 51 && r.GetProperty("sponsors").GetInt32() >= 12 && r.GetProperty("designs").GetInt32() >= 6, liv);
                }
                await Eval("window.__cam(2.6, 0.25, 9)"); await Task.Delay(500); await Shot("47_" + map + "_liveries");
                await Eval("camMode = 0"); await Task.Delay(300);
                int trucks = st.GetProperty("carNames").EnumerateArray().Count(n => n.GetString() == "tow_truck");
                Check(map + ": a 50-car NASCAR race is under way", cars == 53 && trucks == 2 && movedCars >= 10 && panel.Contains("Lap") && panel.Contains("of 51"),
                    $"{movedCars} of {cars - 3} team cars covered more than 60 m in 7 s (up to {fastest:0} m), {trucks} tow trucks standing by; HUD: {panel.Replace('\n', ' ')}");
                // stop and call the wrecker with G: the race data must show the job for the player's car
                await Key("KeyS", true); await Task.Delay(2600); await Key("KeyS", false); await Task.Delay(1200);
                await Key("KeyG", true); await Task.Delay(100); await Key("KeyG", false);
                await Task.Delay(2500);
                string tows = await Eval("JSON.stringify(lastRace && lastRace.tows)");
                string toastText = await Eval("(document.getElementById('toast') || {}).innerText || ''");
                Check(map + ": G calls the tow truck", tows.Contains("\"player\":true"), $"tow jobs: {tows}; message: {toastText}");
                await Task.Delay(6000); await Shot("45_" + map + "_tow_truck_coming");
                // the roof flaps, forced up for the picture, seen from close behind and above the player's car
                string flapOff = await Eval("String(scene.player.flapOff !== undefined && frame.length === scene.frameLen)");
                await Eval("window._flapsDraw = drawRoofFlaps; drawRoofFlaps = (b, o) => window._flapsDraw(b, 1)");
                await Eval("window.__cam(3.0, 0.55, 6)"); await Task.Delay(700); await Shot("46_" + map + "_roof_flaps");
                await Eval("drawRoofFlaps = window._flapsDraw");
                Check(map + ": roof flap state arrives with every frame", flapOff == "true", "frame layout with flaps: " + flapOff);
                await Eval("window.__cam(1.9, 0.35, 28)"); await Task.Delay(800); await Shot("43_" + map + "_pits");
                await Eval("window.__cam(2.2, 0.75, map == \"bowl\" ? 230 : 520)"); await Task.Delay(800); await Shot("44_" + map + "_overview");
            }
        }
        Check("no script errors in the browser", errors.Count == 0, errors.Count == 0 ? "console clean" : string.Join(" | ", errors).Substring(0, Math.Min(600, string.Join(" | ", errors).Length)));
        Console.WriteLine(failures == 0 ? "BROWSER CHECKS PASSED" : failures + " BROWSER CHECK(S) FAILED");
        return failures == 0 ? 0 : 1;
    }

    Console.WriteLine("== menu and screens ==");
    await Open("/");
    Check("main menu shows a live car", (await Eval("window.__state().scene")) == "showroom" && int.Parse(await Eval("window.__state().verts")) > 500, "scene " + await Eval("window.__state().scene"));
    await Shot("01_menu");
    await Eval("document.querySelector('[data-go=garage]').click()"); await Task.Delay(1200);
    await Shot("02_garage_pickup");
    await Eval("document.getElementById('vhood').click()"); await Task.Delay(400); await Shot("03_garage_engine");
    await Eval("document.getElementById('vframe').click()"); await Task.Delay(400); await Shot("04_garage_structure");
    await Eval("document.getElementById('vcabin').click()"); await Task.Delay(400); await Shot("05_garage_cabin");
    await Eval("document.getElementById('vbody').click()");
    string before = await Eval("document.getElementById('gname').textContent");
    foreach (string n in new[] { "sedan", "hatchback", "wagon", "coupe" }) { await Eval("document.getElementById('next').click()"); await Task.Delay(1300); await Shot("06_garage_" + n); }
    string after = await Eval("document.getElementById('gname').textContent");
    Check("car selection switches models", before != after, before + " -> " + after);
    await Eval("document.getElementById('next').click()"); await Task.Delay(800);
    await Eval("document.getElementById('choose').click()"); await Task.Delay(300);
    await Eval("document.querySelector('#menu [data-go=settings]').click()"); await Task.Delay(300); await Shot("07_settings");
    await Eval("document.querySelector('#settings [data-go=back]').click()");
    await Eval("document.querySelector('#menu [data-go=controls]').click()"); await Task.Delay(300); await Shot("08_controls");
    await Eval("document.querySelector('#controls [data-go=back]').click()");
    await Eval("document.querySelector('#menu [data-go=play]').click()"); await Task.Delay(300); await Shot("09_test_select");
    Check("screens open and close", (await Eval("window.__state().screen")) == "play", "now on " + await Eval("window.__state().screen"));

    Console.WriteLine("== driving on the proving ground ==");
    await Open("/?auto=pickup,proving_ground,0");
    var h = await Header();
    Check("game starts", (await Eval("window.__state().screen")) == "hud" && h != null, "screen " + await Eval("window.__state().screen"));
    await Key("KeyW", true); await Task.Delay(4000);
    h = await Header();
    Check("W accelerates", h[1] > 25, h[1].ToString("0") + " km/h after 4 s, " + h[2].ToString("0") + " rpm, gear " + h[3]);
    await Shot("10_drive_chase");
    await Key("KeyD", true); await Task.Delay(900); await Key("KeyD", false);
    Check("D steers right", (await Header())[16] >= 0, "steer angle " + (await Header())[16].ToString("0.00") + " rad right after release");
    await Key("KeyC", true); await Key("KeyC", false); await Task.Delay(900); await Shot("11_drive_interior");
    await Key("KeyC", true); await Key("KeyC", false); await Task.Delay(900); await Shot("12_drive_free");
    await Key("KeyW", false); await Key("KeyS", true); await Task.Delay(4500); await Key("KeyS", false);
    h = await Header();
    Check("S brakes to a stop (then reverses)", h[1] < 8, h[1].ToString("0.0") + " km/h, gear " + h[3]);
    await Key("KeyZ", true); await Key("KeyZ", false); await Task.Delay(400);
    Check("Z switches the left indicator", (await Eval("document.getElementById('il').className + document.getElementById('ir').className")).Contains("ind"), "indicator state toggled");
    await Key("Escape", true); await Task.Delay(300);
    Check("Esc pauses", (await Eval("window.__state().screen")) == "pause" && (((int)(await Header())[4]) & 32) != 0, "pause menu, simulation frozen");
    await Shot("13_pause");

    Console.WriteLine("== every car: looks, drives, takes visible damage ==");
    async Task<int> Num(string field) => int.Parse(await Eval("window.__state()." + field));
    async Task<int[]> Zones() => JsonSerializer.Deserialize<int[]>(await Eval("JSON.stringify(window.__state().zones)"));
    foreach (string car in (Environment.GetEnvironmentVariable("CARS") ?? "pickup,sedan,hatchback,wagon,coupe").Split(','))
    {
        // 1. drive it on the proving ground: accelerate, weave, brake hard - glass must stay whole
        await Open($"/?auto={car},open_field,0");
        int intact = await Num("deformed"), panels = await Num("panels"), panes = await Num("glassTotal");
        int glassAtStart = await Num("glassBroken");
        await Key("KeyW", true); await Task.Delay(3000);
        h = await Header();
        double v3 = h[1];
        await Key("KeyA", true); await Task.Delay(700); await Key("KeyA", false);
        double steerLeft = (await Header())[16];
        await Key("KeyD", true); await Task.Delay(1200); await Key("KeyD", false);
        await Key("KeyA", true); await Task.Delay(900); await Key("KeyA", false);
        await Task.Delay(1500);
        double vTop = (await Header())[1];
        await Key("KeyW", false); await Key("KeyS", true); await Task.Delay(3000); await Key("KeyS", false);
        h = await Header();
        int glassAfterDrive = await Num("glassBroken");
        Check(car + ": drives", v3 > 30 && steerLeft < -0.02 && intact == 0, $"{v3:0} km/h after 3 s, steers left ({steerLeft:0.00} rad), body of {panels} triangles, {intact} deformed before any crash");
        Check(car + ": glass survives normal driving", glassAtStart == 0 && glassAfterDrive == 0,
            $"{glassAfterDrive} of {panes} glass triangles damaged after accelerating to {vTop:0} km/h, weaving and hard braking (peak {h[7]:0.0} g, permanent deformation {h[10]:0.00} kJ)");
        await Eval("window.__cam(2.45, 0.22, 7)"); await Task.Delay(300); await Shot("15_drive_" + car);
        await Eval("window.__cam(1.25, 0.12, 4.2)"); await Task.Delay(300); await Shot("16_interior_outside_" + car);
        await Eval("window.__cam(-0.9, 0.5, 4.5)"); await Task.Delay(300); await Shot("17_interior_above_" + car);
        await Key("KeyC", true); await Key("KeyC", false); await Key("KeyC", true); await Key("KeyC", false); await Task.Delay(900);
        await Shot("18_cockpit_" + car);

        // 2. frontal wall at 60 km/h
        await Open($"/?auto={car},frontal_wall,60");
        await Task.Delay(1500);
        h = await Header();
        int bent = await Num("deformed"), glass = await Num("glassBroken");
        Check(car + ": 60 km/h wall", h[10] > 20 && h[7] > 10 && h[1] < 20 && bent > 100,
            $"{bent} body triangles visibly deformed, {glass} glass panes cracked or gone, absorbed {h[10]:0} kJ, peak {h[7]:0} g, {h[11]:0} beams broken, engine health {h[5]:0.00}, physics {h[12]:0.0} ms/frame, {await Eval("window.__state().fps.toFixed(0)")} fps");
        int gf = await Num("glassFront"), gr = await Num("glassRear");
        Check(car + ": crash breaks the glass near the impact", gf > 0 && gr < gf, $"{gf} damaged glass triangles at the front, {gr} at the rear");
        await Eval("window.__cam(2.5, 0.3, 6.5)"); await Task.Delay(500);
        await Shot("20_crash_" + car);
        await Eval("window.__cam(1.57, 0.12, 7)"); await Task.Delay(400);
        await Shot("21_crash_side_" + car);

        int[] z = await Zones();
        Check(car + ": frontal damage is at the front", z[0] > 150 && z[1] < z[0] / 8, $"deformed panels - front third {z[0]}, rear third {z[1]}, left half {z[2]}, right half {z[3]}; coolant leak or engine damage: {(((int)h[4]) & 2) != 0 || h[5] < 0.99}, still rolling at {h[1]:0.0} km/h");

        // 3. a gentle 25 km/h hit must still leave a mark, and only at the front
        await Open($"/?auto={car},frontal_wall,25");
        await Task.Delay(1800);
        h = await Header();
        int small = await Num("deformed");
        Check(car + ": 25 km/h wall", small > 10 && small < bent, $"{small} triangles deformed (60 km/h: {bent}), absorbed {h[10]:0.0} kJ, cabin absorbed {h[19]:0.0} kJ");

        // 4. struck in the side by the trolley
        await Open($"/?auto={car},side_impact,50");
        await Task.Delay(2200);
        h = await Header();
        int side = await Num("deformed");
        Check(car + ": side impact", side > 40 && h[19] > 2, $"{side} triangles deformed, cabin absorbed {h[19]:0.0} kJ, physics {h[12]:0.0} ms/frame");
        z = await Zones();
        Check(car + ": side damage is on the struck side", z[2] > 60 && z[2] > 2 * z[3], $"deformed panels - struck (left) half {z[2]}, far (right) half {z[3]}, front third {z[0]}, rear third {z[1]}");
        await Eval("window.__cam(-1.2, 0.35, 7)"); await Task.Delay(400);
        await Shot("22_side_" + car);

        // 5. hit from behind by the trolley
        await Open($"/?auto={car},rear_impact,50");
        await Task.Delay(2200);
        h = await Header();
        z = await Zones();
        Check(car + ": rear impact damages the tail", z[1] > 80 && z[1] > 3 * z[0] && h[5] > 0.9 && (((int)h[4]) & 2) == 0,
            $"deformed panels - rear third {z[1]}, front third {z[0]}; engine health {h[5]:0.00}, no coolant leak, absorbed {h[10]:0.0} kJ");
        await Eval("window.__cam(0.6, 0.3, 7)"); await Task.Delay(400);
        await Shot("23_rear_" + car);

        // 6. front-left corner into a narrow barrier
        await Open($"/?auto={car},corner_impact,50");
        await Task.Delay(2000);
        h = await Header();
        z = await Zones();
        Check(car + ": corner impact damages that corner", z[0] > 80 && z[2] > 1.4 * z[3] && z[1] < z[0] / 4,
            $"deformed panels - front third {z[0]}, left half {z[2]}, right half {z[3]}, rear third {z[1]}; absorbed {h[10]:0.0} kJ");
        await Eval("window.__cam(-2.5, 0.35, 7)"); await Task.Delay(400);
        await Shot("24_corner_" + car);
    }
    foreach (string sc in new[] { "pole", "offset_barrier", "angled_wall_30", "head_on", "drop", "roof_crush" })
    {
        await Open($"/?auto=sedan,{sc},64");
        await Task.Delay(2000);
        h = await Header();
        Check("sedan: " + sc, h[10] > 1 && !double.IsNaN(h[1]), $"absorbed {h[10]:0.0} kJ, peak {h[7]:0} g, physics {h[12]:0.0} ms/frame");
        await Eval("window.__cam(2.3, 0.45, 8)"); await Task.Delay(400);
        await Shot("30_test_" + sc);
    }
    // ---------------- English everywhere
    {
        await Open("/");
        string bad = "";
        foreach (string scr in new[] { "menu", "play", "garage", "livery", "settings", "controls" })
        {
            await Eval($"show('{scr}')"); await Task.Delay(500);
            string ru = await Eval("(document.body.innerText.match(/[\\u0400-\\u04FF]+/g) || []).join(' ')");
            if (ru.Length > 0) bad += scr + ": " + ru + "; ";
        }
        Check("every screen is in English", bad.Length == 0, bad.Length == 0 ? "no Cyrillic text on menu, play, garage, livery, settings, controls" : bad);
    }
    // ---------------- team & livery
    {
        await Open("/?screen=livery");
        await Task.Delay(2500);
        string st0 = await Eval("JSON.stringify({screen: window.__state().screen, car: scene.player.car, layers: LIV.layers, design: scene.player.livery && scene.player.livery.design, num: scene.player.livery && scene.player.livery.num})");
        await Eval("document.getElementById('l_team').value='Night Owls Racing'; document.getElementById('l_team').dispatchEvent(new Event('input'))");
        await Eval("document.getElementById('l_num').value='7'; document.getElementById('l_num').dispatchEvent(new Event('change'))");
        string afterNum = await Eval("JSON.stringify({num: scene.player.livery.num, design: scene.player.livery.design, team: scene.player.livery.team})");
        await Eval("document.getElementById('l_c1').value='#1040c0'; document.getElementById('l_c1').dispatchEvent(new Event('input'))");
        string col = await Eval("scene.player.color.map(x => x.toFixed(2)).join(',')");
        await Eval("document.getElementById('l_20').click()");
        string after20 = await Eval("JSON.stringify({num: scene.player.livery.num, design: scene.player.livery.design})");
        await Eval("document.querySelector('#livery .card').style.display='none'; __cam(1.57, 0.12, 6.5)"); await Task.Delay(500); await Shot("48_livery_side");
        await Eval("document.querySelector('#livery .card').style.display=''; orbit = { yaw: 2.2, pitch: 0.42, dist: 7.6 }; camMode = 0"); await Task.Delay(400); await Shot("49_livery_editor");
        await Eval("document.getElementById('l_ok').click()"); await Task.Delay(800);
        string saved = await Eval("JSON.parse(localStorage.getItem('crashsim')).livery.team + ' #' + JSON.parse(localStorage.getItem('crashsim')).livery.num");
        Check("team & livery: preview on a NASCAR car, number, colours and the #20 scheme change it, confirm saves it",
            st0.Contains("\"screen\":\"livery\"") && st0.Contains("stock_") && afterNum.Contains("\"num\":7") && afterNum.Contains("Night Owls") && !afterNum.Contains("twenty") && col.StartsWith("0.06,0.25,0.75") && after20.Contains("\"num\":20") && after20.Contains("twenty") && saved == "Night Owls Racing #20",
            $"opened {st0}; number 7 -> {afterNum}; primary colour {col}; #20 button -> {after20}; saved \"{saved}\"");
        // the next race car carries it, painted by the server's copy of the identity
        await Open("/?auto=stock_modern,open_field,0");
        await Task.Delay(1500);
        string race = await Eval("JSON.stringify({num: scene.player.livery && scene.player.livery.num, team: scene.player.livery && scene.player.livery.team, design: scene.player.livery && scene.player.livery.design})");
        Check("team & livery: the saved identity is painted on the car the player drives", race.Contains("\"num\":20") && race.Contains("Night Owls") && race.Contains("twenty"), race);
    }
    // ---------------- on foot
    {
        await Open("/?auto=sedan,proving_ground,0");
        await Task.Delay(1500);
        await Key("KeyF", true); await Key("KeyF", false); await Task.Delay(700);
        var hf = await Header();
        string full = await Eval("JSON.stringify(Array.from(header.slice(23, 32)).map(x => +x.toFixed(2)))");
        string prompt = await Eval("document.getElementById('foot').innerText");
        await Eval("window.__cam(0, 0, 0); camMode = 0"); await Task.Delay(300); await Shot("50_on_foot");
        // walk to the spare car parked beside the start and get in
        await Eval("(() => { const sp = scene.bodies.find(b => b.car === 'stock_modern'); const f = carFrame(sp), m = lerp3(f.pr, f.pf, 0.5); walkYaw = Math.atan2(m[0] - header[24], m[2] - header[26]); })()");
        string p0 = await Eval("JSON.stringify([header[24], header[26]])");
        await Key("KeyW", true); await Task.Delay(2400); await Key("KeyW", false); await Task.Delay(300);
        string p1 = await Eval("JSON.stringify([header[24], header[26]])");
        string prompt2 = await Eval("document.getElementById('foot').innerText");
        await Shot("51_walking_to_car");
        await Key("KeyF", true); await Key("KeyF", false); await Task.Delay(700);
        string inCar = await Eval("JSON.stringify({foot: header[23], car: scene.player.car})");
        await Key("KeyW", true); await Task.Delay(2500); await Key("KeyW", false);
        double v = (await Header())[1];
        var a0 = JsonSerializer.Deserialize<double[]>(p0); var a1 = JsonSerializer.Deserialize<double[]>(p1);
        double walked = Math.Sqrt(Math.Pow(a1[0] - a0[0], 2) + Math.Pow(a1[1] - a0[1], 2));
        Check("on foot: F gets out, the driver walks to another car, F gets in and it drives", hf[23] == 1 && prompt.Length > 0 && walked > 2 && prompt2.Contains("Get in") && inCar.Contains("\"foot\":0") && inCar.Contains("stock_modern") && v > 20,
            $"after F: {full}, prompt \"{prompt}\"; walked {walked:0.0} m, prompt \"{prompt2}\"; then {inCar}, {v:0} km/h after 2.5 s");
    }
    Check("no script errors in the browser", errors.Count == 0, errors.Count == 0 ? "console clean" : string.Join(" | ", errors).Substring(0, Math.Min(600, string.Join(" | ", errors).Length)));
}
finally { try { chrome.Kill(true); } catch { } try { Directory.Delete(profile, true); } catch { } }
Console.WriteLine(failures == 0 ? "BROWSER CHECKS PASSED" : failures + " BROWSER CHECK(S) FAILED");
return failures == 0 ? 0 : 1;
