<?php
$id = $_GET['id'];
$r = mysqli_query($db, "SELECT * FROM torrents WHERE id = $id");            // 1 sql
$r = mysqli_query($db, "SELECT * FROM torrents WHERE id = " . (int)$id);
$name = mysqli_real_escape_string($db, $_POST['name']);
sql_query("SELECT * FROM users WHERE name = '$name'") or sqlerr();
sql_query("SELECT * FROM users WHERE id = $name");                          // 2 quote
sql_query("SELECT * FROM users WHERE name = " . sqlesc($_POST['name']));
function sqlesc($x) { global $db; if (!is_numeric($x)) $x = "'" . mysqli_real_escape_string($db, $x) . "'"; return $x; }
function getuser($name) { global $db; return $db->query("SELECT * FROM users WHERE username='" . $name . "'"); }
getuser($_COOKIE['user']);                                                  // 3 sql through a function
function clean($x) { return trim($x); }
echo "Hello " . clean($_GET['q']);                                          // 4 html
echo "Hello " . htmlspecialchars(clean($_GET['q']));
$where = array();
foreach ($_GET['cats'] as $c) $where[] = "cat = $c";
$db->query("SELECT * FROM torrents WHERE " . implode(' OR ', $where));      // 5 sql
$ids = implode(',', array_map('intval', $_POST['ids']));
$db->query("DELETE FROM t WHERE id IN ($ids)");
$ids = implode(',', $_POST['ids']);
$db->query("DELETE FROM t WHERE id IN ($ids)");                             // 6 sql
if (!is_numeric($_GET['page'])) die('no');
$db->query("SELECT 1 LIMIT " . $_GET['page']);
include "pages/" . $_GET['p'] . ".php";                                     // 7 include
if (in_array($_GET['s'], ['a', 'b'], true)) include "s/{$_GET['s']}.php";
shell_exec("ffmpeg -i " . $_FILES['f']['name']);                            // 8 cmd
shell_exec("ffmpeg -i " . escapeshellarg($_FILES['f']['name']));
move_uploaded_file($_FILES['f']['tmp_name'], "up/" . $_FILES['f']['name']); // 9 path
move_uploaded_file($_FILES['f']['tmp_name'], "up/" . basename($_FILES['f']['name']));
header("Location: " . $_GET['return']);                                     // 10 redirect
header("Location: index.php?x=" . $_GET['return']);
$s = $db->prepare("SELECT * FROM t WHERE a = ?"); $s->execute([$_GET['x']]);
$q = sprintf("SELECT * FROM t WHERE a = %d AND b = '%s'", $_GET['a'], $db->escape_string($_GET['b'])); $db->query($q);
$q = sprintf("SELECT * FROM t WHERE b = '%s'", $_GET['b']); $db->query($q); // 11 sql
$order = $_GET['order'] == 'asc' ? $_GET['order'] : 'desc';
$db->query("SELECT * FROM t ORDER BY id $order");
$sort = $_GET['sort']; if ($sort != 'name' && $sort != 'size') $sort = 'name';
$db->query("SELECT * FROM t ORDER BY $sort");
$data = unserialize($_COOKIE['data']);                                      // 12 object
class T { private $db; function find(int $id, string $q) { $this->db->query("SELECT $id"); $this->db->query("SELECT '$q'"); } }
(new T)->find($_GET['a'], $_GET['b']);                                      // 13 sql through a method
$u = $_SERVER['HTTP_USER_AGENT']; $db->query(<<<SQL
 INSERT INTO log VALUES ('{$u}')
SQL);                                                                       // 14 sql
?>
<input value="<?= $_GET['q'] ?>"> <?= (int)$_GET['q'] ?>
<a href="<?php echo $_SERVER['PHP_SELF'] ?>">
<?php if ($x): ?><b><?= $name ?></b><?php endif;
echo $_GET['ok']; // acn-safe
