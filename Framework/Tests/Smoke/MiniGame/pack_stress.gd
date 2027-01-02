extends SceneTree

# Pack each imported texture and its remap together. No source PNG in the PCK.
func _initialize():
    var count = OS.get_cmdline_user_args()[0].to_int()
    for i in range(count):
        var meta = "res://Images/%d.png.import" % i
        var config = ConfigFile.new()
        if config.load(meta) != OK:
            quit(1)
            return
        var texture = config.get_value("remap", "path", "")
        var pack = PCKPacker.new()
        if not texture.ends_with(".ctex") or pack.pck_start("res://%d.pck" % i) != OK \
                or pack.add_file(meta, meta) != OK or pack.add_file(texture, texture) != OK \
                or pack.flush() != OK:
            quit(1)
            return
    quit()
