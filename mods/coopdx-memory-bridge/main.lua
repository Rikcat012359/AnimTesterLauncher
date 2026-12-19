-- name: CoopDX Memory Bridge
-- description: Read-only local Mario telemetry for AnimTesterLauncher.

-- This mod does not change Mario's state. It samples documented MarioState
-- fields and publishes a compact snapshot through this mod's local storage.
-- AnimTesterLauncher reads the resulting .sav file from the selected AppData.

local SAMPLE_EVERY_FRAMES = 15
local sampleCounter = 0

local function as_number(value)
    if type(value) ~= "number" then
        return 0
    end
    return value
end

local function as_float(value)
    return string.format("%.6f", as_number(value))
end

local function as_integer(value)
    return string.format("%.0f", as_number(value))
end

-- CObject._pointer is exposed by SM64CoopDX as a 64-bit Lua integer.
-- Keep it in integer formatting so large addresses are not rounded as doubles.
local function as_pointer(value)
    if type(value) ~= "number" then
        return "0"
    end
    return string.format("%d", value)
end

local function publish_local_mario(m)
    if m == nil or m.playerIndex ~= 0 or m.pos == nil or m.vel == nil or m.faceAngle == nil then
        return
    end

    local payload = table.concat({
        "CDX2",
        as_integer(sampleCounter),
        as_integer(m.playerIndex),
        as_float(m.pos.x),
        as_float(m.pos.y),
        as_float(m.pos.z),
        as_float(m.vel.x),
        as_float(m.vel.y),
        as_float(m.vel.z),
        as_float(m.forwardVel),
        as_float(m.slideVelX),
        as_float(m.slideVelZ),
        as_integer(m.action),
        as_integer(m.prevAction),
        as_integer(m.actionState),
        as_integer(m.actionTimer),
        as_integer(m.actionArg),
        as_integer(m.faceAngle.x),
        as_integer(m.faceAngle.y),
        as_integer(m.faceAngle.z),
        as_float(m.intendedMag),
        as_integer(m.intendedYaw),
        as_float(m.floorHeight),
        as_float(m.ceilHeight),
        as_integer(m.waterLevel),
        as_integer(m.floorAngle),
        as_integer(m.health),
        as_integer(m.numCoins),
        as_integer(m.numStars),
        as_integer(m.numLives),
        as_integer(m.cap),
        as_integer(m.capTimer),
        as_integer(m.invincTimer),
        as_integer(m.flags),
        as_integer(m.input),
        as_integer(m.squishTimer),
        as_integer(m.knockbackTimer),
        as_integer(m.wallKickTimer),
        as_integer(m.doubleJumpTimer),
        as_integer(m.currentRoom),
        as_integer(m.freeze and 1 or 0),
        as_float(m.peakHeight),
        as_float(m.quicksandDepth),
        as_integer(m.terrainSoundAddend),
        as_integer(m.collidedObjInteractTypes),
        as_pointer(m._pointer)
    }, "|")

    -- One short local save every 15 game frames; no network packets are sent.
    mod_storage_save("telemetry", payload)
end

hook_event(HOOK_MARIO_UPDATE, function(m)
    if m == nil or m.playerIndex ~= 0 then
        return
    end

    sampleCounter = sampleCounter + 1
    if sampleCounter % SAMPLE_EVERY_FRAMES == 0 then
        publish_local_mario(m)
    end
end)
