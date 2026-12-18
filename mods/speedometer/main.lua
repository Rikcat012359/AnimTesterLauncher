-- name: Speedometer
-- description: Standalone local HUD speedometer; does not change Mario actions or physics.

--------------------------------------------------
-- SPEEDOMETER
-- Independent local setting for each player
--------------------------------------------------

local speedometer_enabled = true

--------------------------------------------------
-- MOD MENU
--------------------------------------------------

local function on_speedometer_toggle(index, value)
    speedometer_enabled = value
end

hook_mod_menu_checkbox(
    "Enable Speedometer",
    true,
    on_speedometer_toggle
)

--------------------------------------------------
-- SPEEDOMETER SETTINGS
--------------------------------------------------

local SPEEDO_BOTTOM = 52
local SPEEDO_SCALE = 2.3

local SIGN_GAP = {
    ["+"] = 6,
    ["-"] = 2
}

--------------------------------------------------
-- SPEED CALCULATION
--------------------------------------------------

local function get_speed(m)
    if m == nil then
        return 0
    end

    return m.forwardVel or 0
end

--------------------------------------------------
-- ROOM ACTIVATION
-- The mod is loaded normally by SM64CoopDX, but the HUD appears only
-- after the local player has joined and synchronized a room.
--------------------------------------------------

local function speedometer_room_is_ready()
    local np = gNetworkPlayers and gNetworkPlayers[0]
    return np ~= nil
        and np.connected == true
        and np.currLevelSyncValid == true
        and np.currAreaSyncValid == true
end

--------------------------------------------------
-- HUD RENDER
--------------------------------------------------

local function render_speedometer()

    if not speedometer_enabled or not speedometer_room_is_ready() then
        return
    end

    local m = gMarioStates[0]

    if m == nil then
        return
    end

    djui_hud_set_resolution(RESOLUTION_DJUI)
    djui_hud_set_font(FONT_NORMAL)

    local forward = get_speed(m)

    local sign = forward < 0 and "-" or "+"
    local digits = string.format("%.0f", math.abs(forward))

    djui_hud_set_font(FONT_HUD)

    local scale = SPEEDO_SCALE
    local gap = SIGN_GAP[sign] * scale

    local sign_width =
        djui_hud_measure_text(sign) * scale

    local width =
        sign_width
        + gap
        + djui_hud_measure_text(digits) * scale

    local x =
        (djui_hud_get_screen_width() - width) / 2

    local y =
        djui_hud_get_screen_height() - SPEEDO_BOTTOM

    --------------------------------------------------
    -- COLOR
    --------------------------------------------------

    local r, g, b = 255, 255, 255

    if forward < -1 then
        r, g, b = 255, 140, 140
    end

    --------------------------------------------------
    -- TEXT POSITION
    --------------------------------------------------

    local number_x = x + sign_width + gap

    local shadow = 2 * scale / 1.15

    --------------------------------------------------
    -- SHADOW
    --------------------------------------------------

    djui_hud_set_color(0, 0, 0, 160)

    djui_hud_print_text(
        sign,
        x + shadow,
        y + shadow,
        scale
    )

    djui_hud_print_text(
        digits,
        number_x + shadow,
        y + shadow,
        scale
    )

    --------------------------------------------------
    -- MAIN TEXT
    --------------------------------------------------

    djui_hud_set_color(r, g, b, 255)

    djui_hud_print_text(
        sign,
        x,
        y,
        scale
    )

    djui_hud_print_text(
        digits,
        number_x,
        y,
        scale
    )

    djui_hud_set_font(FONT_NORMAL)
end

--------------------------------------------------
-- HOOKS
--------------------------------------------------

hook_event(
    HOOK_ON_HUD_RENDER,
    render_speedometer
)
