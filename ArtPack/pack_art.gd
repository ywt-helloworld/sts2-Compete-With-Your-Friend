extends SceneTree

const PORTRAIT_IMPORT := "res://independent_run/images/ascenders_joy.png.import"

func _initialize() -> void:
	var args := OS.get_cmdline_user_args()
	if args.size() != 1:
		push_error("Pass the output .pck path after --.")
		quit(1)
		return

	var metadata := ConfigFile.new()
	var error := metadata.load(PORTRAIT_IMPORT)
	if error != OK:
		push_error("Import the portrait with the Godot editor before packing it.")
		quit(error)
		return

	var texture: String = metadata.get_value("remap", "path", "")
	var pack := PCKPacker.new()
	error = pack.pck_start(args[0])
	if error == OK:
		error = pack.add_file(PORTRAIT_IMPORT, ProjectSettings.globalize_path(PORTRAIT_IMPORT))
	if error == OK:
		error = pack.add_file(texture, ProjectSettings.globalize_path(texture))
	if error == OK:
		error = pack.flush()
	quit(error)
