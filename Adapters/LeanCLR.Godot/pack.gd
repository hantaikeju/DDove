extends SceneTree

func _initialize():
    var args = OS.get_cmdline_user_args()
    var pack = PCKPacker.new()
    if pack.pck_start(args[1]) != OK:
        quit(1)
        return
    for file in args.slice(2):
        if pack.add_file("res://" + file, args[0].path_join(file)) != OK:
            quit(1)
            return
    quit(pack.flush())
